// Allure Report 3 settings for the published test report (spec CI-13). build-report.sh runs
// `allure generate` with this file; see README.md.
import { defineConfig } from "allure";

const env = process.env.TEST_ENV ?? "local";

export default defineConfig({
  name: `ContractDemo tests on ${env}`,
  output: "./build/site",
  // One line per run, carried from the published site to the next run by build-report.sh.
  // It drives the trend charts, each test's history and flaky detection.
  historyPath: "./build/history.jsonl",
  appendHistory: true,
  historyLimit: 100,
  // A test is flaky when its result keeps changing from run to run, or it needed a retry to pass
  // in 10% or more of recent runs.
  flakyDetection: {
    algorithm: "retry-failure-rate",
    retryFailureThreshold: 0.1,
    historyDepth: 30,
  },
  plugins: {
    awesome: {
      options: {
        reportName: `ContractDemo tests on ${env}`,
        reportLanguage: "en",
        singleFile: false,
        groupBy: ["parentSuite", "suite", "subSuite"],
      },
    },
  },
});
