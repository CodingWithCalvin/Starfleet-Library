import {defineConfig} from '@playwright/test';
export default defineConfig({
  testDir: '.', testMatch: '*.spec.js', workers: 1, retries: 0,
  outputDir: '../../work/browser-results',
  use: {baseURL:'http://localhost:5268', viewport:{width:1440,height:1000}, screenshot:'only-on-failure', trace:'retain-on-failure'},
  webServer: {command:'dotnet run --project tests/StarfleetLibrary.Server.Tests -c Release -- --browser',cwd:'../..',
    wait:{stdout:/BROWSER_FIXTURE_READY/},timeout:120000,reuseExistingServer:false}
});
