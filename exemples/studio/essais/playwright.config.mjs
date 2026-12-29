import { defineConfig } from '@playwright/test'

export default defineConfig({
  testMatch: 'studio.spec.mjs',
  workers: 1,
  retries: 0,
  repeatEach: 1,
  forbidOnly: true,
  timeout: 85000,
  globalTimeout: 210000,
  reporter: [['json']],
  outputDir: process.env.STUDIO_ETAT ? new URL('./sorties', `file://${process.env.STUDIO_ETAT}`).pathname : undefined,
})
