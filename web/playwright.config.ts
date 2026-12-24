import { defineConfig, devices } from '@playwright/test';
export default defineConfig({
  testDir: 'e2e', timeout: 60_000, workers: 2, retries: process.env['CI'] ? 1 : 0, reporter: [['list']],
  use: { baseURL: process.env['BASE_URL'] ?? 'http://localhost:4200', trace: 'retain-on-failure', launchOptions: { executablePath: process.env['CHROME_PATH'] } },
  projects: [{ name: 'desktop', use: { ...devices['Desktop Chrome'], viewport: { width: 1360, height: 850 } }, testIgnore: /phone/ }, { name: 'phone', use: { ...devices['Pixel 7'] }, testMatch: /phone/ }],
  webServer: process.env['BASE_URL'] ? undefined : { command: 'node scripts/serve.mjs', url: 'http://localhost:4200', reuseExistingServer: true },
});
