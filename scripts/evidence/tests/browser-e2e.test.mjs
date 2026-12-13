import test from "node:test";
import assert from "node:assert/strict";
import path from "node:path";
import {
    authorizeDevToolsEndpoint,
    Cdp,
    clickWhenEnabled,
    closeBrowser,
    navigateAfterRecoveryReadiness,
    navigateToFreshDocument,
    recoveryEvidencePath,
} from "../browser-e2e-runtime.mjs";

class FakeSocket extends EventTarget {
    closeCalls = 0;
    readyState = 0;
    sent = [];

    send(value) {
        this.sent.push(JSON.parse(value));
    }

    close() {
        this.closeCalls++;
        this.readyState = 2;
    }

    open() {
        this.readyState = 1;
        this.dispatchEvent(new Event("open"));
    }

    disconnect() {
        this.readyState = 3;
        this.dispatchEvent(new Event("close"));
    }
}

const devToolsEndpoint = "ws://127.0.0.1:9222/devtools/page/synthetic-target";

test("browser cleanup continues when Browser.close never responds", async () => {
    const socket = new FakeSocket();
    const cdp = new Cdp(devToolsEndpoint, 9222, () => socket);
    socket.open();

    const started = Date.now();
    await closeBrowser(cdp, 20);

    assert.equal(socket.closeCalls, 1);
    assert.equal(socket.sent[0].method, "Browser.close");
    assert.ok(Date.now() - started < 1000);
});

test("CDP disconnect rejects pending requests", async () => {
    const socket = new FakeSocket();
    const cdp = new Cdp(devToolsEndpoint, 9222, () => socket);
    socket.open();
    const pending = cdp.send("Runtime.evaluate");
    await Promise.resolve();

    socket.disconnect();

    await assert.rejects(pending, /CDP socket closed/);
    cdp.close();
});

test("CDP rejects sends while the socket is closing or closed", async () => {
    for (const readyState of [2, 3]) {
        const socket = new FakeSocket();
        const cdp = new Cdp(devToolsEndpoint, 9222, () => socket);
        socket.open();
        socket.readyState = readyState;

        await assert.rejects(
            cdp.send("Runtime.evaluate"),
            /CDP socket is closing or closed/);
        assert.equal(cdp.pending.size, 0);
        assert.equal(socket.sent.length, 0);
    }
});

test("CDP rejects non-loopback or mismatched DevTools endpoints", () => {
    let socketCreated = false;
    assert.throws(
        () => new Cdp(
            "ws://example.test:9222/devtools/page/synthetic-target",
            9222,
            () => {
                socketCreated = true;
                return new FakeSocket();
            }),
        /authorized loopback target/);
    assert.equal(socketCreated, false);
    assert.throws(
        () => authorizeDevToolsEndpoint(devToolsEndpoint, 9223),
        /authorized loopback target/);
});

test("CDP reconstructs a loopback DevTools endpoint", () => {
    const endpoint = authorizeDevToolsEndpoint(
        "ws://localhost:9222/devtools/page/synthetic-target",
        9222);

    assert.equal(endpoint.href, devToolsEndpoint);
});

test("recovery readiness navigates before checking the reconnect modal", async () => {
    const calls = [];
    let navigated = false;

    await navigateAfterRecoveryReadiness(
        async path => {
            calls.push(`navigate:${path}`);
            navigated = true;
        },
        async (expression, timeout) => {
            assert.equal(navigated, true);
            calls.push(`wait:${timeout}:${expression}`);
        });

    assert.deepEqual(calls, [
        "navigate:/",
        "wait:60000:!document.querySelector('#components-reconnect-modal')?.open",
    ]);
});

test("navigation waits for a fresh document instead of stale readiness", async () => {
    const calls = [];

    await navigateToFreshDocument(
        async expression => {
            assert.equal(expression, "performance.timeOrigin");
            calls.push("read-time-origin");
            return 123.5;
        },
        async url => {
            assert.equal(url, "https://fixture.test/");
            calls.push("navigate");
        },
        async expression => {
            assert.match(expression, /document\.readyState === 'complete'/);
            assert.match(expression, /performance\.timeOrigin !== 123\.5/);
            calls.push("wait");
        },
        "https://fixture.test/");

    assert.deepEqual(calls, ["read-time-origin", "navigate", "wait"]);
});

test("enabled-control click waits for task loading before clicking", async () => {
    const calls = [];
    const selector = ".task-item .button-row > .button.secondary:last-child";

    await clickWhenEnabled(
        async expression => {
            assert.match(expression, /document\.querySelector/);
            assert.match(expression, /!control\.disabled/);
            assert.ok(expression.includes(selector));
            calls.push("wait");
        },
        async clickedSelector => {
            assert.equal(clickedSelector, selector);
            calls.push("click");
        },
        selector);

    assert.deepEqual(calls, ["wait", "click"]);
});

test("recovery receipt path is unique for each browser run", () => {
    const fixtureDirectory = path.join("fixture", "evidence");

    const first = recoveryEvidencePath(fixtureDirectory, "run-one");
    const second = recoveryEvidencePath(fixtureDirectory, "run-two");

    assert.notEqual(first, second);
    assert.equal(path.dirname(first), path.join(fixtureDirectory, "recovery"));
    assert.match(path.basename(first), /^encrypted-recovery-evidence-run-one\.json$/);
});
