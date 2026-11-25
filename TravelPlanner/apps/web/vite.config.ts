import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    // Same-origin calls in dev: no CORS needed and no secrets in the browser.
    proxy: { '/api': 'http://localhost:3000' },
  },
});
