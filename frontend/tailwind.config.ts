import type { Config } from 'tailwindcss'

export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        ledger: {
          paper: '#FAF7F0',
          paperDark: '#F0EAD9',
          ink: '#1E2A4A',
          inkLight: '#2E3E63',
          line: '#D8CFB8',
          gold: '#C89B3C',
          goldDark: '#A87F2C',
          rust: '#B4483B',
          moss: '#3A7D5C',
          slate: '#2B2B2B',
          muted: '#6B7280',
        },
      },
      fontFamily: {
        display: ['"Fraunces"', 'serif'],
        body: ['"Inter"', 'sans-serif'],
        mono: ['"JetBrains Mono"', 'monospace'],
      },
      backgroundImage: {
        'ledger-rule':
          'repeating-linear-gradient(to bottom, transparent, transparent 39px, #D8CFB8 39px, #D8CFB8 40px)',
      },
      boxShadow: {
        stamp: '0 1px 2px rgba(30,42,74,0.08), 0 1px 0 rgba(30,42,74,0.04)',
      },
    },
  },
  plugins: [],
} satisfies Config
