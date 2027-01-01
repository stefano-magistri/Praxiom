# Contributing Guide

This guide covers contributions to Praxiom v1.0.0. Contributions are subject to the repository's [MIT licence](LICENSE).

## Architecture

Use the [solution map](README.md#solution-structure) to identify the affected projects in [Praxiom.slnx](Praxiom.slnx).

- `Praxiom.App` hosts the Blazor Server UI, HTTP endpoints, startup and access policies.
- `Praxiom.Models` defines domain entities and validation. `Praxiom.Shared` holds shared application code.
- `Praxiom.Data` owns the EF Core context and migrations. `Praxiom.Repositories` handles persistence and the unit of work.
- `Praxiom.Services` handles encryption, licensing, PDFs, backups, exports and rich text.
- `Praxiom.LicenseGenerator` supplies the setup helper. `Setup` contains Windows packaging, installation and recovery tools.

## Project Constraints (Must Preserve)

Praxiom targets private use by one doctor on one Windows 10 or 11 PC. Preserve the [Windows identity model](README.md#configuration-and-auth-behavior).

- With `Authentication:UseNegotiate=true`, the `SpecificUserOnly` policy admits only `Authentication:AllowedUsername`. Local licence validation also uses that username and the machine identifier.
- With `Authentication:UseNegotiate=false`, the app omits authentication middleware. Both `SpecificUserOnly` and the fallback policy allow access.

Obtain explicit maintainer approval before implementing changes to this model, including multi-user access, roles or cloud identity providers.

### Environments and approvals

Use **synthetic data only** for all development and testing, including backups, migration fixtures, screenshots and demos.

| Environment | Permitted use |
| --- | --- |
| Development | Build and test locally against an isolated database. The `--demo` flag overwrites the target database. Never run it on a customer installation. |
| Disposable QA | Use only freshly generated, disposable QA identities for automated installer qualification. The `--qa` build discards the private keys. |
| Simulation | Use the reusable QA vendor identity for manual activation, licensing, migration and recovery exercises in disposable Windows Sandboxes. Simulation licences do not work with disposable QA builds. |
| Production | Use approved production trust anchors and separately issued customer licences for licensed installations. Never distribute QA or simulation builds to customers. |

Obtain **explicit maintainer approval** before production operations, including key generation or rotation, licence issuance or reissuance, releases, deployment, migration and recovery.

For a commercial deployment managed by the project, obtain approval for the customer deployment and verify the target machine and Windows user. Use an official GitHub Release or an approved production build. Follow the [vendor quick start](Setup/vendor-quick-start.md) and [production approval procedure](Setup/README.md#production-approval-and-release). These operational approvals do not change the rights granted by the MIT licence.

## Branching and Versioning

### Branch Naming

`main` is the primary development branch and the default PR target. Use descriptive branch names such as

- `feature/<short-topic>` for new features.
- `fix/<short-topic>` for bug fixes.
- `chore/<short-topic>` for maintenance/docs/infra.

Examples:

- `feature/template-search-improvements`
- `fix/pdf-header-overflow`
- `chore/update-ci-cache`

### Version Discipline

After release approval, maintainers tag the reviewed commit on `main` with a numeric version such as `v1.0.0`. The [release workflow](.github/workflows/release.yml) accepts three or four numeric components and derives the installer version from the tag.

Pushing the tag starts the automated release. GitHub Actions checks both tracked production public keys, runs [regression CI](.github/workflows/ci.yml), builds the production installer and publishes a GitHub Release with generated notes, `PraxiomSetup.exe` and `PraxiomMigration-PRODUCTION.exe`.

## Approved Workflow

1. Branch from the latest `main`.
2. Make focused changes with clear scope.
3. Run required validation commands locally.
4. Commit in logical units.
5. Open a PR against `main`.
6. Include impact assessment and testing evidence.

## Quality Gates and Testing

### Required Commands

Run these commands from the repository root before opening a PR. Use Windows, the .NET 10 SDK and Playwright Chromium for PDF and E2E coverage. See the [local development instructions](README.md#local-development) for browser setup.

```powershell
dotnet restore Praxiom.slnx
dotnet build Praxiom.slnx --configuration Release
dotnet test Praxiom.slnx --configuration Release
```

For installer, packaging or deployment changes, also run both checks from the repository root on Windows with PowerShell 7 and Inno Setup 6.

```bat
Setup\build-installer.bat --qa
pwsh -File Setup/test-installer-trust.ps1
```

Verify that `Setup/Output/PraxiomSetup-QA.exe` is non-empty and the trust checks pass. See [installer qualification](Setup/README.md#recovery-and-qualification).

### Test Scope Expectations

- Repository/data layer changes: update/add repository tests.
- Service/PDF/encryption behavior changes: update/add service tests.
- UI navigation/critical user flows changes: verify E2E tests and add where needed.
- Migration-related changes: verify startup migrations and restore compatibility using synthetic backups from earlier versions.
- Documentation-only changes: verify commands and links. No new automated tests are required.

## Impact Assessment Checklist (PR)

Complete every item, including those with no impact.

- Behavior change: `yes/no` and what changed.
- DB schema/migration change: `yes/no` and migration name.
- Installer/deployment impact: `yes/no` and affected scripts or Windows service behaviour.
- Backup/restore impact: `yes/no` and compatibility with earlier backups.
- Config changes required: `yes/no` and keys.
- Security/auth scope impact: `yes/no` and rationale.
- Backward compatibility notes: brief statement.

## Commit and PR Conventions

### Commits

- Keep commits small and purposeful.
- Use imperative, scope-oriented messages.
- Prefer one topic per commit.

Examples:

- `docs: restructure README for portfolio overview`
- `test: add coverage for therapy title duplicate validation`
- `fix: preserve edit timestamp on soft delete`

### Pull Requests

PR descriptions should contain:

- Summary of changes.
- Why the change is needed.
- Impact assessment checklist.
- Evidence of tests run (command list and pass/fail outcome).
- Screenshots if UI-visible behavior changed.

## Review Expectations

Reviewers should verify:

- Scope alignment with project constraints.
- Correctness and regressions, especially around patient/therapy persistence.
- Authentication/authorization behavior remains within approved model.
- Migration and installer safety when touched.
- Adequate automated test coverage.
- Clear rollback path for risky operational changes.

## Security and Privacy Notes

- Never commit private keys, customer licences, activation requests, recovery archives or real patient data. Keep them out of logs, issues, PR evidence and CI artifacts too.
- For production trust changes, commit only the reviewed public anchors `Setup/Trust/provisioning.pub` and `Setup/Trust/recovery.pub`. Verify their provenance independently before approval.

## Documentation Maintenance

When behavior changes, update:

- [README.md](README.md) for user-facing or architectural understanding.
- this file (`CONTRIBUTING.md`) for workflow/maintenance policy changes.
- [Setup instructions](Setup/README.md) and [vendor procedures](Setup/vendor-quick-start.md) when deployment behaviour changes.
