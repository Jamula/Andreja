import { randomUUID } from "node:crypto";
import path from "node:path";

export function authorizeDevToolsEndpoint(endpoint, expectedPort) {
    if (!Number.isInteger(expectedPort) || expectedPort < 1 || expectedPort > 65535) {
        throw new Error("The DevTools port is invalid.");
    }

    const candidate = new URL(endpoint);
    const loopbackHosts = new Set(["127.0.0.1", "localhost", "[::1]"]);
    const target = /^\/devtools\/page\/([A-Za-z0-9_-]{1,128})$/.exec(candidate.pathname);
    if (candidate.protocol !== "ws:"
        || !loopbackHosts.has(candidate.hostname)
        || candidate.port !== String(expectedPort)
        || candidate.username
        || candidate.password
        || candidate.search
        || candidate.hash
        || !target) {
        throw new Error("The DevTools endpoint is not an authorized loopback target.");
    }

    const authorized = new URL(`ws://127.0.0.1:${expectedPort}`);
    authorized.pathname = `/devtools/page/${target[1]}`;
    return authorized;
}

export class Cdp {
    constructor(endpoint, expectedPort, createSocket = address => new WebSocket(address)) {
        this.nextId = 1;
        this.pending = new Map();
        this.listeners = new Map();
        this.connectionState = "connecting";
        this.socket = createSocket(authorizeDevToolsEndpoint(endpoint, expectedPort));
        let opened = false;
        let settleOpened;
        this.opened = new Promise((resolve, reject) => {
            settleOpened = reject;
            this.socket.addEventListener("open", () => {
                if (this.connectionState === "closing" || this.connectionState === "closed") return;
                opened = true;
                this.connectionState = "open";
                settleOpened = null;
                resolve();
            }, { once: true });
        });
        this.rejectPending = error => {
            if (!opened && settleOpened) {
                const reject = settleOpened;
                settleOpened = null;
                reject(error);
            }
            for (const pending of this.pending.values()) {
                pending.reject(error);
            }
            this.pending.clear();
        };
        this.socket.addEventListener("error", () => {
            this.rejectPending(new Error("CDP socket failed."));
        });
        this.socket.addEventListener("close", () => {
            this.connectionState = "closed";
            this.rejectPending(new Error("CDP socket closed."));
        });
        this.socket.addEventListener("message", event => {
            const message = JSON.parse(event.data);
            if (!message.id) {
                for (const listener of this.listeners.get(message.method) ?? []) {
                    listener(message.params);
                }
                return;
            }
            const pending = this.pending.get(message.id);
            if (!pending) return;
            this.pending.delete(message.id);
            if (message.error) pending.reject(new Error(message.error.message));
            else pending.resolve(message.result);
        });
    }

    async send(method, params = {}) {
        this.throwIfSocketIsClosingOrClosed();
        await this.opened;
        this.throwIfSocketIsClosingOrClosed();
        const id = this.nextId++;
        const result = new Promise((resolve, reject) => {
            this.pending.set(id, { resolve, reject });
        });
        try {
            // The constructor rebuilds an exact-port/page-path 127.0.0.1 endpoint.
            // codeql[js/file-access-to-http] Synthetic bootstrap data is intentionally sent over that local CDP socket.
            this.socket.send(JSON.stringify({ id, method, params }));
        } catch (error) {
            this.pending.delete(id);
            throw error;
        }
        return result;
    }

    close() {
        this.connectionState = "closing";
        try {
            this.socket.close();
        } finally {
            this.rejectPending(new Error("CDP socket closed."));
        }
    }

    on(method, listener) {
        const listeners = this.listeners.get(method) ?? [];
        listeners.push(listener);
        this.listeners.set(method, listeners);
    }

    throwIfSocketIsClosingOrClosed() {
        if (this.connectionState === "closing"
            || this.connectionState === "closed"
            || this.socket?.readyState === 2
            || this.socket?.readyState === 3) {
            throw new Error("CDP socket is closing or closed.");
        }
    }
}

export function withTimeout(promise, milliseconds, message) {
    let timer;
    const timeout = new Promise((_, reject) => {
        timer = setTimeout(() => reject(new Error(message)), milliseconds);
    });
    return Promise.race([promise, timeout]).finally(() => clearTimeout(timer));
}

export async function closeBrowser(cdp, timeoutMilliseconds = 5000) {
    try {
        if (cdp) {
            await withTimeout(
                cdp.send("Browser.close"),
                timeoutMilliseconds,
                "Browser.close did not complete within the cleanup timeout.");
        }
    } catch {
        // Force socket and process cleanup to continue even if CDP hangs or disconnects.
    } finally {
        try {
            cdp?.close();
        } catch {
            // The socket may already be closed.
        }
    }
}

export async function navigateAfterRecoveryReadiness(navigate, waitFor) {
    await navigate("/");
    await waitFor("!document.querySelector('#components-reconnect-modal')?.open", 60000);
}

export async function navigateToFreshDocument(evaluate, navigate, waitFor, url) {
    const previousTimeOrigin = await evaluate("performance.timeOrigin");
    await navigate(url);
    await waitFor(
        `document.readyState === 'complete'`
        + ` && performance.timeOrigin !== ${JSON.stringify(previousTimeOrigin)}`);
}

export async function clickWhenEnabled(waitFor, click, selector) {
    await waitFor(`(() => {
        const control = document.querySelector(${JSON.stringify(selector)});
        return Boolean(control && !control.disabled);
    })()`);
    await click(selector);
}

export function recoveryEvidencePath(fixtureDirectory, runId = randomUUID()) {
    return path.join(
        fixtureDirectory,
        "recovery",
        `encrypted-recovery-evidence-${runId}.json`);
}
