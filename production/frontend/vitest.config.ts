import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  // Khớp alias `@/*` trong vite.config.ts để test resolve được import của Arc.
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    css: false,
    restoreMocks: true,
    clearMocks: true,
    // Radix + Motion trong jsdom cần thêm thời gian cho vòng đời menu/dialog kết thúc.
    testTimeout: 30000,
    hookTimeout: 30000,
  },
});
