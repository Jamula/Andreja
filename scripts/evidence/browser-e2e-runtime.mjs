import { randomUUID } from "node:crypto";
import path from "node:path";

export class Cdp {
    constructor(url, createSocket = address => new WebSocket(address)) {
        this.nextId = 1;
        this.pending = new Map();
        this.listeners = new Map();
        this.socket = createSocket(url);
        let opened = false;
        let settleOpened;
        this.opened = new Promise((resolve, reject) => {
            settleOpened = reject;
            this.socket.addEventListener("open", () => {
                opened = true;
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
        await this.opened;
        const id = this.nextId++;
        const result = new Promise((resolve, reject) => {
            this.pending.set(id, { resolve, reject });
        });
        try {
            this.socket.send(JSON.stringify({ id, method, params }));
        } catch (error) {
            this.pending.delete(id);
            throw error;
        }
        return result;
    }

    close() {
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

export function recoveryEvidencePath(fixtureDirectory, runId = randomUUID()) {
    return path.join(
        fixtureDirectory,
        "recovery",
        `encrypted-recovery-evidence-${runId}.json`);
}
