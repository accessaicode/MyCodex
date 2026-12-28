// Synthetic parent control with real framed authorization pipes and signatures.
// No browser, desktop actions, profiles, or user policy changes.
// Run on Windows: node tools/diagnostics/Test-BrowserUseControl.mjs
import assert from 'node:assert/strict';
import net from 'node:net';
import { randomUUID, randomBytes, createPublicKey, verify } from 'node:crypto';
import { EventEmitter, once } from 'node:events';
import { test } from 'node:test';
import { createBrowserUseControl } from '../../src/MyCodex.Infrastructure/BrowserUse/Host/browser-use-control.mjs';

assert.equal(process.platform, 'win32', 'These tests require Windows named pipes.');
const PIPE_PREFIX = String.raw`\\.\pipe\mycodex-browser-access-`;

function framed(value) {
    const bytes = Buffer.from(JSON.stringify(value));
    const header = Buffer.alloc(4);
    header.writeUInt32LE(bytes.length);
    return Buffer.concat([header, bytes]);
}

async function request(access, overrides = {}) {
    const params = { executorId: access.executorId, sessionId: 'thread-1', turnId: 'turn-1',
        nonce: randomBytes(32).toString('hex'), ...overrides };
    const socket = net.createConnection(access.pipePath);
    socket.on('error', () => {});
    await once(socket, 'connect');
    return new Promise((resolve, reject) => {
        let buffer = Buffer.alloc(0);
        const timer = setTimeout(() => { socket.destroy(); reject(new Error('Bridge response timeout')); }, 2500);
        socket.on('close', () => { clearTimeout(timer); resolve({ disconnected: true }); });
        socket.on('data', chunk => {
            buffer = Buffer.concat([buffer, chunk]);
            if (buffer.length < 4 || buffer.length < buffer.readUInt32LE() + 4) return;
            clearTimeout(timer);
            socket.destroy();
            try {
                const response = JSON.parse(buffer.subarray(4).toString('utf8'));
                assert.equal(response.id, 'browser-policy');
                assert.equal(response.jsonrpc, '2.0');
                const { payload, signature } = response.result;
                const key = createPublicKey({ key: Buffer.from(access.verifyingIdentity, 'base64'), type: 'spki', format: 'der' });
                assert.equal(verify(null, Buffer.from(payload), key, Buffer.from(signature, 'base64')), true);
                const decision = JSON.parse(payload);
                assert.equal(payload, JSON.stringify({ domain: 'codex.browserAccess.v1', request: params, allowed: decision.allowed }));
                resolve({ allowed: decision.allowed });
            } catch (error) { reject(error); }
        });
        socket.write(framed({ jsonrpc: '2.0', id: 'browser-policy', method: 'browser/access', params }));
    });
}

function fixture(t) {
    const events = [];
    const observed = new EventEmitter();
    const bridge = createBrowserUseControl({
        emit(event) { events.push(event); observed.emit(event.event, event); }
    });
    t.after(() => bridge.shutdown());
    return { bridge, events, observed };
}

async function allocate(bridge, { publish = true, bind = true } = {}) {
    const { slot } = await bridge.control({ command: 'allocate' });
    const access = await bridge.control({ command: 'allocateBrowser', slot });
    assert.equal(access.pipePath.slice(0, PIPE_PREFIX.length), PIPE_PREFIX);
    assert.deepEqual([...access.pipePath.slice(0, 9)].map(character => character.charCodeAt(0)), [92, 92, 46, 92, 112, 105, 112, 101, 92]);
    if (publish) await bridge.control({ command: 'publishBrowser', slot });
    if (bind) {
        await bridge.control({ command: 'bind', slot, thread: 'thread-1' });
        await bridge.control({ command: 'begin', slot, turn: 'turn-1' });
    }
    return { slot, access };
}

test('browser-only host authorizes its page pipe without creating a desktop pipe', async t => {
    const observed = new EventEmitter();
    const bridge = createBrowserUseControl({ emit: event => observed.emit(event.event, event) });
    t.after(() => bridge.control({ command: 'shutdown' }));
    const { slot, pipePath } = await bridge.control({ command: 'allocate', helperHome: process.cwd() });
    assert.equal(pipePath, undefined);
    const access = await bridge.control({ command: 'allocateBrowser', slot });
    await bridge.control({ command: 'publishBrowser', slot });
    await bridge.control({ command: 'bind', slot, thread: 'thread-1' });
    await bridge.control({ command: 'begin', slot, turn: 'turn-1' });
    const preparing = once(observed, 'browserPrepare');
    const result = request(access);
    const [event] = await preparing;
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    assert.deepEqual(await result, { allowed: true });
    await bridge.control({ command: 'end', slot, turn: 'turn-1' });
    await bridge.control({ command: 'remove', slot });
});

test('real signed access waits for parent preparation and reports exact live context', async t => {
    const { bridge, observed, events } = fixture(t);
    const { access } = await allocate(bridge);
    const notification = once(observed, 'browserPrepare');
    const response = request(access);
    const [event] = await notification;
    assert.deepEqual(Object.keys(event).sort(), ['event', 'executorId', 'id', 'thread', 'turn']);
    assert.equal(event.executorId, access.executorId);
    assert.equal(event.thread, 'thread-1');
    assert.equal(event.turn, 'turn-1');
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    assert.deepEqual(await response, { allowed: true });
    assert.equal(events.length, 1);
});

test('the host cannot authorize before explicit ACL publication or for a foreign context', async t => {
    const { bridge, observed, events } = fixture(t);
    const { slot, access } = await allocate(bridge, { publish: false });
    assert.deepEqual(await request(access), { allowed: false });
    assert.equal(events.length, 0);
    await bridge.control({ command: 'publishBrowser', slot });
    for (const overrides of [{ sessionId: 'foreign' }, { turnId: 'foreign' }, { executorId: randomUUID() }])
        assert.deepEqual(await request(access, overrides), { allowed: false });
    assert.equal(events.length, 0);
    const eventPromise = once(observed, 'browserPrepare');
    const response = request(access);
    const [event] = await eventPromise;
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: false });
    assert.deepEqual(await response, { allowed: false });
});

test('unknown, duplicate and nonboolean approval results cannot approve another request', async t => {
    const { bridge, observed } = fixture(t);
    const { access } = await allocate(bridge);
    let eventPromise = once(observed, 'browserPrepare');
    let response = request(access);
    let [event] = await eventPromise;
    await bridge.control({ command: 'browserPrepareResult', requestId: randomUUID(), prepared: true });
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: 'true' });
    assert.deepEqual(await response, { allowed: false });
    eventPromise = once(observed, 'browserPrepare');
    response = request(access);
    const [next] = await eventPromise;
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    await bridge.control({ command: 'browserPrepareResult', requestId: next.id, prepared: false });
    assert.deepEqual(await response, { allowed: false });
});

test('end revokes pending authorization and ignores a late approval', async t => {
    const { bridge, observed } = fixture(t);
    const { slot, access } = await allocate(bridge);
    const notification = once(observed, 'browserPrepare');
    const response = request(access);
    const [event] = await notification;
    await bridge.control({ command: 'end', slot, turn: 'turn-1' });
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    assert.deepEqual(await response, { disconnected: true });
    assert.deepEqual(await request(access), { allowed: false });
});

for (const transition of ['bind', 'begin']) test(`${transition} revokes the previous authorization on session transition`, async t => {
    const { bridge, observed } = fixture(t);
    const { slot, access } = await allocate(bridge);
    const notification = once(observed, 'browserPrepare');
    const response = request(access);
    const [event] = await notification;
    await bridge.control({ command: transition, slot, thread: 'thread-2', turn: 'turn-2' });
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    assert.deepEqual(await response, { disconnected: true });
});

test('rejects foreign slots and concurrent browser allocations for one slot', async t => {
    const { bridge } = fixture(t);
    const foreign = randomUUID();
    await assert.rejects(bridge.control({ command: 'allocateBrowser', slot: foreign }));
    await assert.rejects(bridge.control({ command: 'publishBrowser', slot: foreign }));
    const { slot } = await bridge.control({ command: 'allocate' });
    const results = await Promise.allSettled([
        bridge.control({ command: 'allocateBrowser', slot }), bridge.control({ command: 'allocateBrowser', slot })
    ]);
    assert.equal(results.filter(result => result.status === 'fulfilled').length, 1);
    assert.equal(results.filter(result => result.status === 'rejected').length, 1);
});

test('end after begin and stale end cannot revive or cancel another turn', async t => {
    const { bridge, events } = fixture(t);
    const { slot, access } = await allocate(bridge);
    await bridge.control({ command: 'begin', slot, turn: 'turn-2' });
    assert.equal(await bridge.control({ command: 'end', slot, turn: 'turn-1' }), false);
    await bridge.control({ command: 'end', slot, turn: 'turn-2' });
    assert.deepEqual(await request(access, { turnId: 'turn-2' }), { allowed: false });
    assert.equal(events.length, 0);
});

test('cancelling browser allocation closes its late pipe without reviving the binding', async t => {
    const { bridge } = fixture(t);
    const { slot } = await bridge.control({ command: 'allocate' });
    const allocating = bridge.control({ command: 'allocateBrowser', slot });
    const rejected = assert.rejects(allocating);
    await bridge.control({ command: 'removeBrowser', slot });
    await rejected;
    await assert.rejects(bridge.control({ command: 'publishBrowser', slot }));
    const replacement = await bridge.control({ command: 'allocateBrowser', slot });
    assert.ok(replacement.executorId);
});

test('browser revocation keeps conversation lifecycle and other sessions alive', async t => {
    const { bridge, observed } = fixture(t);
    const first = await allocate(bridge);
    const second = await allocate(bridge);
    await bridge.control({ command: 'bind', slot: second.slot, thread: 'thread-2' });
    await bridge.control({ command: 'begin', slot: second.slot, turn: 'turn-2' });
    await bridge.control({ command: 'removeBrowser', slot: first.slot });
    await assert.rejects(request(first.access));
    assert.equal(await bridge.control({ command: 'end', slot: first.slot, turn: 'turn-1' }), true);
    await bridge.control({ command: 'begin', slot: first.slot, turn: 'next-turn' });
    await bridge.control({ command: 'remove', slot: first.slot });
    const notification = once(observed, 'browserPrepare');
    const response = request(second.access, { sessionId: 'thread-2', turnId: 'turn-2' });
    const [event] = await notification;
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    assert.deepEqual(await response, { allowed: true });
});

test('remove and shutdown revoke live policy requests and close every authorization pipe', async t => {
    const { bridge, observed } = fixture(t);
    const { slot, access } = await allocate(bridge);
    const notification = once(observed, 'browserPrepare');
    const response = request(access);
    const [event] = await notification;
    await bridge.control({ command: 'remove', slot });
    assert.deepEqual(await response, { disconnected: true });
    await bridge.control({ command: 'browserPrepareResult', requestId: event.id, prepared: true });
    await assert.rejects(request(access));
    const second = await allocate(bridge);
    await bridge.control({ command: 'shutdown' });
    await assert.rejects(request(second.access));
    await assert.rejects(bridge.control({ command: 'allocate' }));
    await bridge.shutdown();
});
