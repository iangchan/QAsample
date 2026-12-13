# Case study 0003: a deploy failed because GitHub ran it on AWS

> **Date:** 2026-12-13 · **Status:** fixed 2026-12-13 in `313db69`; not yet seen passing on an AWS runner (see [Resolution](#resolution))
> **Evidence:** [deploy run 49054892342](https://github.com/iangchan/QAsample/actions/runs/49054892342) (failed) · [failed log excerpt](evidence/0003/deploy-49054892342-failed.log) · [passing log excerpt](evidence/0003/deploy-49031668534-passed.log) from [run 49031668534](https://github.com/iangchan/QAsample/actions/runs/49031668534)
>
> Case study 0002 is reserved for the user-management bugs that the E2E tests found the same day ([evidence](evidence/0002/)); it will be written once they're fixed.

## Summary

A push that changed only E2E tests (`c73842c`) passed CI and built image 0.1.20, but its deploy to dev failed at the database migration step. Nothing in the commit touched the app, the image's migrations or the pipeline. The same workflow had deployed successfully four hours earlier.

The difference was the machine. GitHub-hosted runners don't always run in the same cloud: every earlier deploy job had run on **Azure**, and this one ran on **AWS** (`us-west-2`). The migration tool signs in to Azure SQL with a *default credential chain*, which probes for a managed identity at the cloud metadata address `169.254.169.254`. On Azure that probe answers "no identity here" and the chain moves on to the Azure CLI login the workflow set up. On AWS the same address is AWS's own metadata service, which answered **401 Unauthorized**, and the chain gave up before reaching the CLI login.

No harm was done: the job failed before pointing the Container App at the new image, so dev stayed on 0.1.19, and the runner's temporary SQL firewall rule was removed as designed.

## What happened

| When (UTC) | Event |
|---|---|
| 2026-12-12 22:00 | [Run 49031668534](https://github.com/iangchan/QAsample/actions/runs/49031668534) deploys 0.1.19. Deploy job runs on `Cloud: Azure, Region: centralus`. Migration attempt 1 hits a paused database (error 40613), attempt 2 succeeds |
| 2026-12-13 02:0x | Push of `c73842c` (E2E tests only). CI passes and publishes image `sha256:c366cb89…` as 0.1.20 |
| 02:10:13 | [Run 49054892342](https://github.com/iangchan/QAsample/actions/runs/49054892342) starts. Deploy job runs on `Cloud: AWS, Region: us-west-2` |
| 02:10:57 | Migration attempt 1: signs in, reaches the paused database, error 40613 (normal on a cold start) |
| 02:11:27–02:12:28 | Attempts 2–4: `DefaultAzureCredential: failed to acquire a token`. `ManagedIdentityCredential` got `RESPONSE 401` from `GET http://169.254.169.254/metadata/identity/oauth2/token` |
| 02:12:58 | `Migrations failed after 4 attempts.` Firewall rule removed; image, verify and record steps skipped |

## Why it failed

The migration step ran `sqlcmd --authentication-method ActiveDirectoryDefault`. That uses the Azure SDK's `DefaultAzureCredential`, which tries a list of sign-in methods in order and uses the first that works:

1. **Environment variables** (a client secret or certificate): not set, skipped.
2. **Workload identity** (Kubernetes): not configured, skipped.
3. **Managed identity**: asks `169.254.169.254` for a token.
4. **Azure CLI**: the login the workflow's `azure/login` step created with OIDC. This is the one the pipeline relies on.

Step 3 is where the cloud matters. `169.254.169.254` is a link-local address that **every** major cloud uses for its own instance metadata service:

- On an **Azure** runner, Azure's service answers that the machine has no managed identity, which the SDK treats as "not available here" and moves on to step 4.
- On an **AWS** runner, AWS's service answers instead. It doesn't speak Azure's protocol and returned 401. The SDK treats a real error response as "managed identity exists but failed", so it stops there.

Attempt 1 on the AWS runner did get a token and reach the database, and attempts 2–4 didn't. Why the first attempt behaved differently wasn't established. The likely cause is timing in the SDK's first, short-timeout probe of the metadata address, but the fix doesn't depend on it.

### Why it was hard to spot

The retry loop's warning said `Attempt N failed (the database may be resuming)` for every failure. That was true for attempt 1 and misleading for attempts 2–4, which were sign-in failures. The real error was in the lines above each warning.

## Resolution

**Make the step say which identity it uses.** The migration step now sets:

```yaml
env:
  AZURE_TOKEN_CREDENTIALS: AzureCLICredential
```

This tells `DefaultAzureCredential` to use only the Azure CLI login, so it never probes the metadata address. `sqlcmd` has no `--authentication-method` value for the Azure CLI directly, so this environment variable is the supported route. It's honoured by the Azure SDK for Go (azidentity) from 1.11; the pinned sqlcmd v1.11.0 bundles azidentity v1.14.1.

The retry warning now reads `see the error above: often the database resuming`, so it no longer blames the database for every failure.

Options considered and rejected:

- **Just re-run the job.** It would probably land on Azure and pass, but the same failure would return whenever GitHub picks AWS.
- **Pin the job to an Azure-hosted runner.** The workflow's runner label (`ubuntu-latest`) names an OS image, not a cloud. Controlling the machine means larger or self-hosted runners, at a cost the project doesn't need, and the step would still depend on a guess about its machine.
- **A SQL login with a password.** It would avoid Azure sign-in altogether, but adds a long-lived secret, against the pipeline's no-stored-credentials design (DEP-04 step 1).

**Outcome (2026-12-13):** [deploy run 49059724445](https://github.com/iangchan/QAsample/actions/runs/49059724445) for `313db69` passed every step and put 0.1.21 on dev ([log excerpt](evidence/0003/deploy-49059724445-fixed.log)). The migration step ran with `AZURE_TOKEN_CREDENTIALS: AzureCLICredential`. Attempt 1 hit the paused database (40613) and the new warning pointed at that error; attempt 2 applied the migrations. Verification confirmed revision `ca-contractdemo-dev--0000007` runs the deployed digest, and the record job committed `192548f`. This job ran on `Cloud: Azure, Region: eastus2`, so it proves the change works on Azure, not yet on AWS (see below). Time from failure to a fixed deploy: about an hour.

## What this demonstrates

- **Implicit defaults depend on the environment.** A credential chain that "just works" is really a series of guesses about the machine it runs on. When the machine changes, the guesses change. Naming the credential makes the behaviour the same everywhere.
- **Hosted infrastructure isn't uniform.** "GitHub-hosted Ubuntu runner" describes the software image, not the cloud, region or network underneath it.
- **Fail safe, then diagnose.** The deploy's order (migrate, then switch the image, then verify) meant a failure left dev on the last good version with nothing to roll back.
- **Read the first error, not the last.** The final `##[error]` line said only that migrations failed; the cause was in the SDK's per-credential output above it.

## Gaps and follow-ups

- **The AWS path isn't proven yet.** The first deploy with the fix ran on Azure, which shows the change doesn't break anything but not that it fixes the AWS case. That's proven the first time a deploy job lands on AWS and passes; record the run here when it happens.
- **Other Azure sign-ins in the workflow** (`az` commands) use the CLI login directly and weren't affected.
- **GitHub deletes run logs after 90 days**, which is why the relevant excerpts are saved in [`evidence/0003/`](evidence/0003/).
