import { randomUUID } from 'node:crypto';
import { createBrowserAccessHost } from './browser-access-host.mjs';

const identity = value => typeof value === 'string' && /^[A-Za-z0-9._:-]{1,200}$(?![\s\S])/.test(value);

// Website grants stay in the browser service. This host owns only live session authorization.
export function createBrowserUseControl({ emit }) {
    const slots = new Map();
    const bindings = new Map();
    const allocating = new Map();
    const pending = new Map();
    let stopping = false;
    const invalid = () => new Error('BROWSER_CONTEXT_INVALID');
    const access = createBrowserAccessHost({ authorize: (request, { signal }) => new Promise(resolve => {
        if (stopping || signal.aborted) { resolve(false); return; }
        const id = randomUUID();
        const finish = allowed => {
            pending.delete(id);
            signal.removeEventListener('abort', abort);
            resolve(allowed === true && !signal.aborted && !stopping);
        };
        const abort = () => finish(false);
        pending.set(id, finish);
        signal.addEventListener('abort', abort, { once: true });
        try { emit({ event: 'browserPrepare', id, executorId: request.executorId,
            thread: request.sessionId, turn: request.turnId }); }
        catch { finish(false); }
    }) });

    async function shutdown() {
        if (stopping) return;
        stopping = true;
        for (const finish of [...pending.values()]) finish(false);
        await access.shutdown();
        bindings.clear();
        allocating.clear();
        slots.clear();
    }

    async function allocateBrowser(slot) {
        if (bindings.has(slot) || allocating.has(slot)) throw invalid();
        const token = {};
        allocating.set(slot, token);
        try {
            const created = await access.allocate();
            if (stopping || !slots.has(slot) || allocating.get(slot) !== token) {
                await access.remove(created.executorId);
                throw invalid();
            }
            bindings.set(slot, created);
            return created;
        } finally { if (allocating.get(slot) === token) allocating.delete(slot); }
    }

    async function removeBrowser(slot) {
        allocating.delete(slot);
        const binding = bindings.get(slot);
        bindings.delete(slot);
        if (binding) await access.remove(binding.executorId);
    }

    return {
        shutdown,
        async control(request) {
            if (stopping) throw invalid();
            if (request.command === 'browserPrepareResult') {
                pending.get(request.requestId)?.(request.prepared === true);
                return null;
            }
            if (request.command === 'shutdown') { await shutdown(); return true; }
            if (request.command === 'allocate') {
                if (slots.size >= 256) throw invalid();
                const slot = randomUUID();
                slots.set(slot, { thread: null, turn: null });
                return { slot };
            }
            const session = slots.get(request.slot);
            if (!session) throw invalid();
            if (request.command === 'allocateBrowser') return allocateBrowser(request.slot);
            if (request.command === 'removeBrowser') { await removeBrowser(request.slot); return true; }
            if (request.command === 'remove') {
                slots.delete(request.slot);
                await removeBrowser(request.slot);
                return true;
            }
            const binding = bindings.get(request.slot);
            switch (request.command) {
                case 'publishBrowser':
                    if (!binding) throw invalid();
                    access.publish(binding.executorId);
                    return true;
                case 'bind':
                    if (!identity(request.thread)) throw invalid();
                    if (binding) access.bind(binding.executorId, request.thread);
                    if (session.thread !== request.thread) session.turn = null;
                    session.thread = request.thread;
                    return true;
                case 'begin':
                    if (!session.thread || !identity(request.turn)) throw invalid();
                    if (binding) access.begin(binding.executorId, request.turn);
                    session.turn = request.turn;
                    return true;
                case 'end':
                    if (session.turn !== request.turn || session.turn === null) return false;
                    if (binding) access.end(binding.executorId, request.turn);
                    session.turn = null;
                    return true;
                default: throw invalid();
            }
        }
    };
}
