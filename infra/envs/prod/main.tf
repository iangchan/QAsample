# Prod: promoted by hand from QA, only if QA's tests passed for the build (spec 10.1, ADR 0016).
# Everything an environment needs is in infra/modules/environment; this file holds what's
# particular to prod.
module "environment" {
  source = "../../modules/environment"

  environment         = "prod"
  sql_admin_object_id = var.sql_admin_object_id

  # No test hooks in prod: the routes don't exist (TH-01), and their key isn't created. The
  # module refuses a prod plan that turns either back on.
  aspnetcore_environment = "Production"
  test_hooks_enabled     = false

  # Visitors use prod, so it keeps running if the month's free database allowance runs out,
  # and bills the extra, within the subscription's budget (ADR 0002).
  free_limit_exhaustion_behavior = "BillOverUsage"

  # One warm copy, so visitors don't wait for the app to start (spec 10.1). The database can
  # still auto-pause, so the first visit after a quiet hour may still wait for it to resume.
  min_replicas = 1
}
