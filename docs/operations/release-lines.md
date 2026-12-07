# Release lines

## Current configuration

The lines are listed in
[Support and qualification](../support-and-qualification.md#framework-release-lines);
`.github/release-policy.json` is their source.
[D-018](../decisions/D-018-release-lines-and-monotonic-publication.md)
records the decision. The branch name of a line is exact: the `x` in
`maintenance/10.x` is literal, not a wildcard. At most one line is the active
owner of a package major.

## Normal release

A release of an active line follows
[Release publication](release-publication.md), started on the branch of the
line; the release policy on `main` decides whether the line may publish the
version.

## Prepare and activate a line

1. Create the branch of the line from the commit of the last release it
   maintains, here `v10.7.3`; skip this step when the branch exists:

   ```sh
   git push origin "$(git rev-parse 'v10.7.3^{commit}')":refs/heads/maintenance/10.x
   ```

2. In a pull request into `main`, set the line in `lines` of
   `.github/release-policy.json` to state `prepared`:

   ```json
   {
     "sourceRef": "refs/heads/maintenance/10.x",
     "role": "maintenance",
     "packageMajor": 10,
     "channel": "stable-and-prerelease",
     "upstreamStage": "ga",
     "state": "prepared"
   }
   ```

   Raise `revision`. Only one line owns a package major, so `main` must have
   another `packageMajor` before a maintenance line of the same major is
   prepared. `.github/dependabot.yml` must list every active line; while it
   differs, the job `policy / Check` of the pull request fails and its job
   summary shows the expected file under `Expected .github/dependabot.yml`.
   Copy that file into `.github/dependabot.yml` and push it to the pull
   request.

3. Qualify the line without publishing:

   ```sh
   gh workflow run release-candidate.yml --repo doka-labs/Doka.EntityFrameworkCore.SafeMigrations --ref maintenance/10.x -f version=10.7.4 -f qualification-only=true
   ```

4. In a second pull request into `main`, set the state of the line to
   `active`.

A prepared line can be qualified, only an active line can publish. To end a
line, set its state to `inactive` in the same way.

## Stable status and Latest

GitHub marks a release Latest only when it is a stable version strictly newer
than the current Latest; a pre-release or a maintenance release of a lower
version never becomes Latest. So Latest always shows the newest stable
version, also when an older line publishes later. A 10.x maintenance release
remains stable after a stable 11.x exists, but it does not become Latest.

## Failure and recovery

### Line rejected by the release policy

**Detect.** `release-policy-check.yml` or the preflight fails with a message
about the line.

**Collect evidence.** The message of the failed job and the policy on `main`:

```sh
gh api repos/doka-labs/Doka.EntityFrameworkCore.SafeMigrations/contents/.github/release-policy.json --jq .content | base64 --decode
```

**Act.**

1. Correct the entry of the line or the `VersionPrefix` of its branch in a
   pull request.
2. Start the failed run again.

**Verify.** The policy check passes for the line.

## Ongoing qualification and dependency servicing

Dependabot opens version updates per active line from
`.github/dependabot.yml`; each update runs the CI of its line. Its security
updates go to the default branch only, so the audit of every other line is
what reports a vulnerable dependency there. `dependency-audit.yml` audits
`main` every night, and `maintenance.yml` runs the tests of every database
target once a week on `main`. `release-lines.yml` dispatches both workloads
on every other active line at its protected head and verifies each run.

`.github/dependabot-template.yml` holds the entries that
`.github/dependabot.yml` repeats for every active line:

- NuGet packages, GitHub Actions and the .NET SDK are proposed weekly, each
  with at most one open pull request, three days after a version appeared.
  The NuGet packages and the actions each share one group.
- The release policy keeps `Microsoft.Extensions.*`,
  `Doka.EntityFrameworkCore.MySql`, `Npgsql.EntityFrameworkCore.PostgreSQL`
  and `dotnet-ef` at the major of their line and the EF Core packages at the
  framework of their line, so two lines are serviced independently.
- Database images are proposed monthly as one group: MySQL and MariaDB only
  as patches within their line, PostgreSQL within its major. A new server
  line is a support decision.

When the support of a line ends, complete an affected publication first, then
set the line to `inactive`; its schedules and Dependabot entries end with the
state. Tags, releases and their evidence stay.

## Primary sources

- [GitHub: Get the latest release](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)
- [GitHub: About rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets)
