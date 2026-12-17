// Starts `ng serve` on the port Aspire assigns (PORT), or 4200 when run on its own.
// A script instead of `ng serve --port $PORT` so it works the same in PowerShell, cmd and bash.
import { spawn } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ng = path.join(webRoot, 'node_modules', '@angular', 'cli', 'bin', 'ng.js');
const port = process.env.PORT ?? '4200';

const child = spawn(process.execPath, [ng, 'serve', '--port', port, '--host', 'localhost'], {
  cwd: webRoot,
  stdio: 'inherit',
});
child.on('exit', (code) => process.exit(code ?? 0));
for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => child.kill(signal));
}
