import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  resolve: {
    // Alias `@/*` → `src/*`, khớp với `paths` trong tsconfig.json.
    // Arc UI (uiarc.dev) và shadcn CLI dùng alias này cho mọi import nội bộ.
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    strictPort: true,
  },
  build: {
    sourcemap: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          const path = id.replace(/\\/g, '/');
          // Match subpaths too: otherwise shared React helpers can be pulled
          // into the canvas chunk and make Home download the map engine.
          if (/\/node_modules\/(react|react-dom|scheduler)\//.test(path)) return 'react';
          if (/\/node_modules\/(konva|react-konva)\//.test(path)) return 'konva';
        },
      },
    },
  },
});
