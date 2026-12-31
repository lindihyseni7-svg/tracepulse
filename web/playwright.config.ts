import { defineConfig } from "@playwright/test";

// Expects the app on port 5080 with Monitoring__AllowPrivateAddresses=true, because the tests check a small server of their own.
export default defineConfig({
  testDir: "e2e",
  timeout: 60_000,
  fullyParallel: true,
  reporter: process.env.CI ? "github" : "list",
  use: { baseURL: process.env.E2E_URL ?? "http://localhost:5080", viewport: { width: 1280, height: 860 }, trace: "retain-on-failure", contextOptions: { reducedMotion: "reduce" } },
});
