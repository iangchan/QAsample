# QA: promoted by hand from dev (spec 10.1, ADR 0016), where the test suites run against the
# build that will go to prod. Everything an environment needs is in infra/modules/environment;
# this file holds what's particular to QA.
module "environment" {
  source = "../../modules/environment"

  environment         = "qa"
  sql_admin_object_id = var.sql_admin_object_id

  # Not Production, so test hooks and Swagger stay on (TH-01, spec 10.1), but not Development
  # either: no developer exception page showing stack traces.
  aspnetcore_environment = "Staging"
  test_hooks_enabled     = true

  # ADR 0002: pause, don't bill, if the month's free database allowance runs out.
  free_limit_exhaustion_behavior = "AutoPause"
}
