// Dev server proxy: the browser talks to one origin, the Angular dev server forwards API and SignalR traffic.
// Under Aspire the API address arrives through service discovery variables; otherwise the API's own dev port.
const target =
  process.env['services__api__https__0'] ?? process.env['services__api__http__0'] ?? 'http://localhost:5180';

export default {
  '/api': { target, secure: false, changeOrigin: true },
  '/hubs': { target, secure: false, changeOrigin: true, ws: true },
};
