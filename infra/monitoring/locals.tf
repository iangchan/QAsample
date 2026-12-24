locals {
  tags = {
    project     = "contractdemo"
    environment = "monitoring"
    managed_by  = "terraform"
  }

  prod      = "deployment_environment_name=\"prod\""
  http      = "http_server_request_duration_seconds_count{${local.prod}}"
  http_5xx  = "http_server_request_duration_seconds_count{${local.prod}, http_response_status_code=~\"5..\"}"
  bad_login = "contractdemo_sign_ins_total{${local.prod}, account=~\"unknown|other\", outcome=~\"failed|locked_out\"}"

  # OPS-10: the weekly report is emailed in the quarter hour before prod's demo reset (DM-03,
  # Mondays 05:00 UTC, set in infra/modules/environment/jobs.tf), so it covers the week's visitors
  # before their data is wiped. Grafana rules can't run on a calendar, so the rule checks the time
  # itself: its trigger query returns 1 only from 04:45 to 04:59 on Mondays (UTC).
  report_trigger = "vector(1) and on() (day_of_week() == 1) and on() (hour() == 4) and on() (minute() >= 45)"

  # Each UTC day's unique visitors (the gauge's highest value that day; max() across revisions,
  # since a deploy starts a new series), one point per day for the last 7 days.
  daily_visitors = {
    for k, signed_in in { all = "any", signed_in = "yes" } :
    k => "(max(max_over_time(contractdemo_visitors_today{${local.prod}, signed_in=\"${signed_in}\"}[1d])))[7d:1d]"
  }
  sign_ins = "contractdemo_sign_ins_total{${local.prod}"
  actions  = "contractdemo_contract_actions_total{${local.prod}"

  # The report's numbers: one query each, shown in the email by its letter. "or vector(0)" makes a
  # week with nothing in it say 0 rather than leave the number out.
  report_queries = {
    V = "sum_over_time(${local.daily_visitors.all}) or vector(0)"
    D = "max_over_time(${local.daily_visitors.all}) or vector(0)"
    S = "sum_over_time(${local.daily_visitors.signed_in}) or vector(0)"
    I = "sum(increase(${local.sign_ins}, outcome=\"succeeded\"}[7d])) or vector(0)"
    F = "sum(increase(${local.sign_ins}, outcome=~\"failed|locked_out\"}[7d])) or vector(0)"
    C = "sum(increase(${local.actions}, action=\"contract.created\"}[7d])) or vector(0)"
    A = "sum(increase(${local.actions}}[7d])) or vector(0)"
  }

  report_description = join(" ", [
    "Visitors: {{ printf \"%.0f\" $values.V.Value }} (each day's unique visitors, added up; the busiest day had {{ printf \"%.0f\" $values.D.Value }}).",
    "Signed in: {{ printf \"%.0f\" $values.S.Value }} (counted the same way).",
    "Sign-ins: {{ printf \"%.0f\" $values.I.Value }} succeeded, {{ printf \"%.0f\" $values.F.Value }} failed.",
    "Contracts: {{ printf \"%.0f\" $values.C.Value }} created, {{ printf \"%.0f\" $values.A.Value }} actions in all (created, submitted, approved and so on).",
    "Approximate: a visitor is one internet address per UTC day, so someone who came on three days counts three times, and a restart loses that day's count so far.",
  ])

  # One entry per alert rule. query: PromQL that returns one number; op and threshold: when it
  # counts as bad ("gt" above, "lt" below); for: how long it must stay bad before an email;
  # no_data: what an empty result means.
  prod_rules = [
    {
      name          = "Prod is down"
      summary       = "Prod's liveness page is failing from Grafana's probes."
      description   = "Most of Grafana's probes couldn't load /health/live for 4 minutes. Visitors probably can't reach the site. If \"Prod is silent\" isn't firing too, the app may be up but unreachable."
      query         = "avg(probe_success{job=\"contractdemo-prod\"})"
      op            = "lt"
      threshold     = 0.5
      for           = "4m"
      range_seconds = 600
      no_data       = "NoData" # the check itself stopped reporting: worth an email
      severity      = "critical"
    },
    {
      name          = "Prod is silent"
      summary       = "No metrics from prod for 10 minutes."
      description   = "Prod sends its numbers every minute, visitors or not. Silence means it crashed, Azure stopped it, or it can't reach Grafana (for example, a revoked token)."
      query         = "absent_over_time(dotnet_process_memory_working_set_bytes{${local.prod}}[10m])"
      op            = "gt"
      threshold     = 0
      for           = "0s"
      range_seconds = 600
      no_data       = "OK" # absent_over_time returns nothing while metrics arrive
      severity      = "critical"
    },
    {
      # A new kind of 5xx starts a new series, whose first count increase() can't see. The
      # second half catches that: a 5xx series that didn't exist 10 minutes ago.
      name          = "Prod server errors"
      summary       = "Prod answered requests with server errors (5xx)."
      description   = "At least one request got a 5xx response in the last 10 minutes. The demo should have none: check prod's logs for the exception."
      query         = "(sum(increase(${local.http_5xx}[10m])) > 0) or (count(${local.http_5xx} unless ${local.http_5xx} offset 10m) > 0)"
      op            = "gt"
      threshold     = 0
      for           = "0s"
      range_seconds = 1200
      no_data       = "OK" # no 5xx series at all
      severity      = "warning"
    },
    {
      # Needs some traffic: one slow request (the database waking up) shouldn't page anyone.
      name          = "Prod is slow"
      summary       = "Prod's slowest 5% of responses took over 2 seconds for 10 minutes."
      description   = "95th percentile response time above 2 s, with at least 20 requests in each 10 minutes. Likely the database (case study 0012) or the app running short of CPU."
      query         = "histogram_quantile(0.95, sum by (le) (rate(http_server_request_duration_seconds_bucket{${local.prod}}[10m]))) and on() (sum(increase(${local.http}[10m])) > 20)"
      op            = "gt"
      threshold     = 2
      for           = "10m"
      range_seconds = 600
      no_data       = "OK" # too little traffic to judge
      severity      = "warning"
    },
    {
      name          = "Prod sign-in guessing"
      summary       = "Many failed sign-ins on names that aren't demo accounts."
      description   = "More than 10 failed or locked-out sign-ins on unknown names in 15 minutes: someone may be guessing user names. Lockout (AUTH-05) and the rate limit (AUTH-06) slow them down; prod's logs show the requests."
      query         = "sum(increase(${local.bad_login}[15m]))"
      op            = "gt"
      threshold     = 10
      for           = "0s"
      range_seconds = 900
      no_data       = "OK"
      severity      = "warning"
    },
  ]
}
