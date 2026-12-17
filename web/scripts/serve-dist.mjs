// Serves the production build (npm run build) the way a real web server would, so the service worker and the
// installable operator app can be tried locally: `ng serve` rewrites index.html, which the service worker rejects.
// Static files from dist/, index.html for app routes, and /api and /hubs (including WebSockets) forwarded to the API.
import { createReadStream, statSync } from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const root = path.join(webRoot, 'dist', 'millpulse-web', 'browser');
const port = Number(process.env.PORT ?? 4300);
const api = new URL(
  process.env['services__api__http__0'] ?? process.env['services__api__https__0'] ?? 'http://localhost:5180',
);

const types = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json',
  '.webmanifest': 'application/manifest+json',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.txt': 'text/plain; charset=utf-8',
};

const forwarded = (url) => url.startsWith('/api/') || url.startsWith('/hubs/');

function sendFile(res, file, cacheControl) {
  res.writeHead(200, { 'content-type': types[path.extname(file)] ?? 'application/octet-stream', 'cache-control': cacheControl });
  createReadStream(file).pipe(res);
}

const server = http.createServer((req, res) => {
  if (forwarded(req.url)) {
    const upstream = http.request(
      { host: api.hostname, port: api.port, method: req.method, path: req.url, headers: { ...req.headers, host: api.host } },
      (answer) => {
        res.writeHead(answer.statusCode ?? 502, answer.headers);
        answer.pipe(res);
      },
    );
    upstream.on('error', () => {
      res.writeHead(502, { 'content-type': 'text/plain' });
      res.end('The MillPulse API is not reachable.');
    });
    req.pipe(upstream);
    return;
  }

  const pathname = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
  const file = path.join(root, path.normalize(pathname));
  if (!file.startsWith(root)) {
    res.writeHead(403).end();
    return;
  }
  try {
    if (statSync(file).isFile()) {
      // Hashed bundles never change; everything else is checked on every load.
      const hashed = /-[A-Za-z0-9]{8}\.(js|css)$/.test(file);
      sendFile(res, file, hashed ? 'public, max-age=31536000, immutable' : 'no-cache');
      return;
    }
  } catch {
    // Not a file: an app route such as /operator, unless it looks like a missing asset.
  }
  if (path.extname(pathname)) {
    res.writeHead(404, { 'content-type': 'text/plain' }).end('Not found');
    return;
  }
  sendFile(res, path.join(root, 'index.html'), 'no-cache');
});

// SignalR WebSockets: pass the upgrade through to the API untouched.
server.on('upgrade', (req, socket, head) => {
  if (!forwarded(req.url)) {
    socket.destroy();
    return;
  }
  const upstream = net.connect(Number(api.port), api.hostname, () => {
    const headers = Object.entries({ ...req.headers, host: api.host }).map(([k, v]) => `${k}: ${v}`);
    upstream.write(`${req.method} ${req.url} HTTP/1.1\r\n${headers.join('\r\n')}\r\n\r\n`);
    upstream.write(head);
    upstream.pipe(socket).pipe(upstream);
  });
  upstream.on('error', () => socket.destroy());
  socket.on('error', () => upstream.destroy());
});

server.listen(port, 'localhost', () =>
  console.log(`MillPulse production build on http://localhost:${port} (API ${api.origin})`),
);
