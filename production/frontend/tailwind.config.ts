import type { Config } from 'tailwindcss'

export default {
  darkMode: 'class',
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        // Dark theme surfaces
        base: {
          DEFAULT: '#0d0f10',
          light: '#111315',
          card: '#1a1c1e',
          cardhover: '#222528',
        },
        // Brand green
        brand: {
          DEFAULT: '#00e676',
          dark: '#1fd15a',
          deep: '#00c853',
          header: '#0e3d2f',
          headerlight: '#14543f',
          dim: '#0a2a21',
        },
        blue: {
          brand: '#00b0ff',
        },
        muted: '#9ca3af',
      },
      fontFamily: {
        sans: [
          '"Be Vietnam Pro"',
          'Inter',
          'Roboto',
          'system-ui',
          '-apple-system',
          'Segoe UI',
          'sans-serif',
        ],
      },
      borderRadius: {
        card: '12px',
      },
      boxShadow: {
        card: '0 4px 20px rgba(0, 0, 0, 0.35)',
        cardhover: '0 10px 30px rgba(0, 0, 0, 0.5)',
        glow: '0 0 24px rgba(0, 230, 118, 0.25)',
      },
      maxWidth: {
        page: '1200px',
      },
    },
  },
  plugins: [],
} satisfies Config
