import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import path from 'path';

const rendererRoot = path.resolve(__dirname, 'src/renderer');

export default defineConfig({
  define: {
    __APP_VERSION__: JSON.stringify('0.1.0'),
  },
  resolve: {
    alias: {
      'adofai-ipc': path.resolve(__dirname, 'vendor/adofai-ipc/src'),
      '@components': path.resolve(rendererRoot, 'components'),
      '@styles': path.resolve(rendererRoot, 'styles'),
      '@windows': path.resolve(rendererRoot, 'windows'),
      '@hooks': path.resolve(rendererRoot, 'hooks'),
      '@api': path.resolve(rendererRoot, 'api'),
      '@assets': path.resolve(rendererRoot, 'assets'),
      '@utils': path.resolve(rendererRoot, 'utils'),
      '@stores': path.resolve(rendererRoot, 'stores'),
      '@constants': path.resolve(rendererRoot, 'constants'),
      '@contexts': path.resolve(rendererRoot, 'contexts'),
      '@plugins': path.resolve(rendererRoot, 'plugins'),
      '@config': path.resolve(rendererRoot, 'config'),
      '@shared': path.resolve(__dirname, 'src/types'),
      '@src': path.resolve(__dirname, 'src/'),
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/renderer/__tests__/setup.ts'],
    projects: [
      {
        extends: true,
        test: {
          name: 'unit',
          include: ['src/**/*.test.{ts,tsx}'],
          exclude: ['src/**/*.compiled.test.{ts,tsx}'],
        },
      },
      {
        // The app is built through the React Compiler (vite.config.ts); its
        // memoization can keep stale reads that plain tests never see.
        extends: true,
        plugins: [
          react({
            babel: {
              plugins: [
                [
                  'babel-plugin-react-compiler',
                  {
                    sources: (filename: string) =>
                      !filename.includes('stores/signals/'),
                  },
                ],
              ],
            },
          }),
        ],
        test: {
          name: 'compiled',
          include: ['src/**/*.compiled.test.{ts,tsx}'],
        },
      },
    ],
  },
});
