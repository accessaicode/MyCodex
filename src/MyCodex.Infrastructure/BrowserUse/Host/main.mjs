import { createBrowserUseControl } from './browser-use-control.mjs';

const write = value => process.stdout.write(JSON.stringify(value) + '\n');
if (process.platform !== 'win32' || process.arch !== 'x64') {
    write({ event: 'fatal', code: 'BROWSER_INVALID_ENVIRONMENT' });
    process.exit(1);
}

try {
    const surfaces = createBrowserUseControl({ emit: write });
    let closing = false;
    async function stop() {
        if (closing) return;
        closing = true;
        try { await surfaces.shutdown(); process.exit(0); }
        catch { write({ event: 'fatal', code: 'BROWSER_CLOSE_TIMEOUT' }); }
    }
    let buffer = '';
    process.stdin.setEncoding('utf8');
    process.stdin.on('data', chunk => {
        buffer += chunk;
        if (Buffer.byteLength(buffer, 'utf8') > 1024 * 1024) {
            write({ event: 'fatal', code: 'BROWSER_CONTROL_TOO_LARGE' });
            void stop();
            return;
        }
        for (;;) {
            const end = buffer.indexOf('\n');
            if (end < 0) break;
            const line = buffer.slice(0, end);
            buffer = buffer.slice(end + 1);
            let request;
            try {
                request = JSON.parse(line);
                if (request === null || typeof request !== 'object' ||
                    !(Number.isSafeInteger(request.id) || typeof request.id === 'string')) throw new Error();
            } catch { write({ error: { code: 'BROWSER_INVALID_CONTROL' } }); continue; }
            // Do not serialize this queue: an end must cancel a waiting approval/acquisition.
            surfaces.control(request).then(result => {
                write({ id: request.id, result });
                if (request.command === 'shutdown') void stop();
            }, failure => {
                write({ id: request.id, error: { code: /^BROWSER_[A-Z_]+$/.test(failure?.code) ?
                    failure.code : 'BROWSER_CONTROL_FAILED' } });
            });
        }
    });
    process.stdin.on('end', () => { void stop(); });
    process.on('SIGTERM', () => { void stop(); });
    // Version 2 requires parent policy preparation for browser authorization.
    write({ ready: true, protocolVersion: 2, pid: process.pid });
} catch {
    write({ event: 'fatal', code: 'BROWSER_COMPONENT_CONTRACT' });
    process.exit(1);
}
