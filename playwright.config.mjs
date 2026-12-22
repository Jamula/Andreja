import { defineConfig } from "@playwright/test";

const origin = "http://127.0.0.1:5187";

export default defineConfig({
  testDir: "./tests/ui",
  fullyParallel: false,
  workers: 1,
  reporter: "list",
  use: {
    baseURL: origin,
    browserName: "chromium",
    launchOptions: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH
      ? { executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH }
      : {},
  },
  projects: [
    { name: "phone", use: { viewport: { width: 320, height: 900 } } },
    { name: "tablet", use: { viewport: { width: 768, height: 900 } } },
    { name: "desktop", use: { viewport: { width: 1280, height: 900 } } },
  ],
  webServer: {
    command: "dotnet run --project src/Andreja.AppHost --configuration Debug --no-launch-profile --urls http://127.0.0.1:5187",
    url: `${origin}/health/ready`,
    reuseExistingServer: false,
    timeout: 180_000,
    env: {
      ASPNETCORE_ENVIRONMENT: "Development",
      Andreja__OpenLoops__PublicOrigin: origin,
      Andreja__Operations__DataProtectionKeysPath: "../../artifacts/playwright-keys",
      DOTNET_CLI_TELEMETRY_OPTOUT: "1",
      TESTINGPLATFORM_TELEMETRY_OPTOUT: "1",
    },
  },
});
