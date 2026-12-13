import test from "node:test";
import assert from "node:assert/strict";
import path from "node:path";
import {
    Cdp,
    closeBrowser,
    recoveryEvidencePath,
} from "../browser-e2e-runtime.mjs";

class FakeSocket extends EventTarget {
    closeCalls = 0;
    sent = [];

    send(value) {
        this.sent.push(JSON.parse(value));
    }

    close() {
        this.closeCalls++;
    }
}

test("browser cleanup continues when Browser.close never responds", async () => {
    const socket = new FakeSocket();
    const cdp = new Cdp("ws://synthetic", () => socket);
    socket.dispatchEvent(new Event("open"));

    const started = Date.now();
    await closeBrowser(cdp, 20);

    assert.equal(socket.closeCalls, 1);
    assert.equal(socket.sent[0].method, "Browser.close");
    assert.ok(Date.now() - started < 1000);
});

test("CDP disconnect rejects pending requests", async () => {
    const socket = new FakeSocket();
    const cdp = new Cdp("ws://synthetic", () => socket);
    socket.dispatchEvent(new Event("open"));
    const pending = cdp.send("Runtime.evaluate");
    await Promise.resolve();

    socket.dispatchEvent(new Event("close"));

    await assert.rejects(pending, /CDP socket closed/);
    cdp.close();
});

test("recovery receipt path is unique for each browser run", () => {
    const fixtureDirectory = path.join("fixture", "evidence");

    const first = recoveryEvidencePath(fixtureDirectory, "run-one");
    const second = recoveryEvidencePath(fixtureDirectory, "run-two");

    assert.notEqual(first, second);
    assert.equal(path.dirname(first), path.join(fixtureDirectory, "recovery"));
    assert.match(path.basename(first), /^encrypted-recovery-evidence-run-one\.json$/);
});
