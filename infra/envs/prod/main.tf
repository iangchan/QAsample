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

  # Prod is the public demo site: demo sign-ins on the sign-in page, data restored weekly
  # (DM-01, DM-03), and the daily contract job on a schedule (JOB-03). Dev and QA do neither:
  # their tests reset data and run the daily job through the test hooks.
  demo_enabled      = true
  daily_job_enabled = true

  # OPS-04: send metrics to Grafana Cloud (ADR 0023). The token is grafana-metrics-token in
  # prod's Key Vault, stored by hand (README, "Metrics").
  metrics = {
    endpoint    = "https://otlp-gateway-prod-ca-east-0.grafana.net/otlp"
    instance_id = "1973266"
  }

  # OPS-08: warn the subscription's Owners as prod's monthly cost climbs. The app alone is about
  # $18 a month; the rest is headroom for the database billing over its free allowance (above).
  budget = {
    amount     = 30
    start_date = "2026-12-01"
  }
}
