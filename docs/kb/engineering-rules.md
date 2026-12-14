# Repository instructions for coding agents

**Status:** Implemented
**Last Updated:** 2026-12-14
**Audience:** Developers and coding agents
**Last verified:** 2026-12-14 against 155530db8 (task checker and entry points)
**Code:** `AGENTS.md`, `.github/copilot-instructions.md`, `scripts/kb/check_task.py`, `scripts/kb/check_kb.py`, `scripts/Test-Martlet.ps1`, `scripts/Invoke-MartletMcp.ps1`, `scripts/Clean-Martlet.ps1`

These are the full repository rules, linked from the short root bootstrap.
The [knowledge base contract](knowledge-base.md) also applies to every change.

These instructions apply throughout Martlet. Follow more specific instructions
and explicit user constraints as well. Read the relevant contracts and current
implementation before editing; historical plans are not evidence of completion.

Before you change a rule, find the file that owns it in the
[decision map](../DECISION_MAP.md). Change the owner, not the pages and tools
that only show its result, and update the map when an owner moves. Use the
names in the [glossary](../GLOSSARY.md) in code, UI text and docs; do not add
a new name for a concept that is there.

## Highest priority: autonomous, autopilot-style work

Work autonomously end to end as if in autopilot mode. Make the decisions, do
the work and finish it without waiting on the owner. Do not stop for routine
confirmation, plan approval or choice questionnaires; state material
assumptions briefly and continue. Stop only for a genuine blocker or an action
outside the authorization boundaries below.

## Default: deliver through merge

For an implementation request: inspect, implement, validate, commit, publish a
pull request and merge into `main`. Routine branch creation, commits, PR
publication and normal merging are authorized by default once the change is
validated; do not stop at a plan, a local patch or an open PR when the
requested work can be completed safely. Do not ask "should I proceed?" at each
step.

An explicit review-only, planning, local-only, no-push, draft, approval-hold or
no-merge request overrides this default. Existing task-specific holds remain
binding. Make routine decisions directly using best practices and repository
evidence. Ask only when missing authority or a consequential unresolved decision
cannot responsibly be resolved from the user's goal and available evidence.

## Decisive autonomous loop engineering

- Be aggressive about completing the requested outcome, not defensive about
  preserving obsolete designs. Replace them when warranted, updating affected
  callers, contracts, migration paths and documentation together. Keep scope
  focused; decisiveness is not permission for unrelated rewrites or unsafe work.
- Deliver working production paths early, not endless disabled foundations,
  stubs or configuration-only milestones. Wire the actual supported route
  through its callers. Preserve required consent, opt-in defaults and
  qualification gates; report remaining prerequisites honestly rather than
  enabling an unqualified feature.
- Investigate uncertainty in current code, documentation and local evidence.
  Choose the simplest complete solution and act without routine
  questionnaires, speculative scaffolding or repeated plans.
- Fix root causes across affected callers and documentation; do not silently
  reduce scope to finish.
- Continue through each next authorized step without routine approval prompts.
  If blocked, try reasonable alternatives within scope and authorization, then
  preserve the work and report the exact blocker and smallest human action
  needed. Do not repeat unsuccessful attempts without new evidence.
- Batch relevant reads and avoid duplicate investigation. When work changes
  code or files, distinguish local work, open review and verified
  integration; completion requires a working persistent result, not a
  proposal or queued merge.

### Task record and stop rules

Start with one local work loop. Before editing, save one JSON record in the
session files outside the checkout. Set `$record` to its full path in PowerShell.
Keep secrets and private data out of the record. Do not commit it.

Define one local check and its expected result for each acceptance criterion.
Include all applicable [validation steps](../VALIDATION.md#the-flow).
For example, save a copy of this plan as `$fixture` to test missing evidence:

```json
{
  "goal": "Reject incomplete evidence.",
  "inputs": "A record with no observed result.",
  "output": "A local checker diagnostic.",
  "constraints": "Use Python only. Do not execute recorded commands.",
  "done_when": [
    {
      "check": "python scripts\\kb\\check_task.py $fixture",
      "expected": "Exit 2 and identify done_when[0].observed."
    }
  ],
  "decisions": [],
  "dead_ends": [],
  "attempts": [],
  "risks": "The checker cannot verify the truth of a result.",
  "next_step": "Run the negative case."
}
```

1. Run `python scripts\kb\check_task.py --plan $record` before edits.
   Correct missing fields or checks first. Keep the agreed criteria intact.
2. For a bug, reproduce the reported failure with a focused check before the fix (red).
   Save that result. Run the same check after the fix and require success (green).
   Never weaken a check, skip a case or change an expectation to get a pass.
3. After each attempt, append the command or action, revision, result and retry reason to `attempts`.
   Record decisions in `decisions` and failed approaches in `dead_ends`.
   Keep `risks` and `next_step` current. Use text for each note.
4. Compare each local result with `expected`. Add `observed` with the actual values
   or an evidence path to that criterion. Set `status` to `pass` only for a match.
   Mark gaps `failed` or `not run` with the reason. Never count missing evidence as success.
5. Stop the loop on success, the same failure twice, three attempts at the same problem,
   or an earlier budget limit. Retry only with new evidence or a different approach.
   At a limit, hand off the gap and the smallest next action. Do not publish an incomplete result.
6. Before publication, run `python scripts\kb\check_task.py $record` without `--plan`.
   Require exit zero. This checks record completeness, not correctness.
   Check the evidence itself and follow [publication and merge](#publication-and-merge).
   Record the verified result and any remaining risks.

Split work only when real dependencies justify separate workers.
Give each local worker an isolated worktree, explicit inputs, owned files, checks and a budget.
Use the same handoff for workers and blocked tasks: output and revision, checks,
expected and observed results, attempts, gaps, risks and next step.
The integration owner must collect all required results before proceeding.
Reuse evidence only while the inputs, relevant code and environment still match.
Repeat affected checks after integration.

On resume, read the record and confirm the current checkout and external state first.
Check for existing issues, pushes, pull requests, merges and releases before repeating an action.
Do not repeat an operation with an unknown outcome.
Verify explicit approval before any irreversible action. If approval is missing, stop and ask.
Respect all [authorization boundaries](#authorization-boundaries) and holds.

## File issues for problems you find

When you find a bug, defect or other problem during a task and you do not fix
it in the same change, file a GitHub issue so that it is not lost. This
applies to problems in the code, tests, scripts, tools and documentation.
Examples are a test that fails on `origin/main`, a flaky test, a crash, a
wrong result, a setting that is not shared, a slow path, a broken script and
a wrong or old document.

1. Search the open issues first (`gh issue list --search "<words>"`). If an
   issue is there, add a comment with your new evidence instead.
2. File the issue in `throndir2/Martlet` with the app's `create_issue` tool
   when it is available. Otherwise use `gh issue create`.
3. Give it a short, specific title and a body that tells what happens, what
   you expected, how to make it happen again (commands, files and lines), the
   commit or branch, and the error or log text.
4. Add the labels that apply: a kind (`bug`, `reliability`, `performance`,
   `security`, `settings-sync`, `tech-debt`, `ux`, `documentation`), one
   `area: ...` label and, when you can tell, one `priority: ...` label.
5. Link the issue in your PR description and in any `tests\known-failures.txt`
   line or code comment about the problem.

Do not file an issue for a problem that your change makes and fixes before
merge. Do not put secrets, API keys, private data or personal paths in an
issue. Never assign an issue to Copilot or any other cloud agent.

## Write in Simplified Technical English

Write responses, progress updates, PR descriptions and developer
documentation in ASD-STE100 Simplified Technical English (STE), so that
technical text is easy to understand. Give as much detail as the reader needs;
do not cut useful information only to be short.

- Use simple, common words, each with only one meaning. Use the same word for
  the same thing every time.
- Keep sentences short: no more than 20 words in an instruction and no more
  than 25 words in a description. Put one instruction in each sentence.
- Use the active voice. Write instructions in the imperative and write
  procedures as numbered steps.
- Keep each paragraph to one topic and no more than six sentences.
- Use a technical term only when it is necessary, and explain it in simple
  words the first time.
- Do not use slang, idioms or unexplained abbreviations.

User-facing text (`CHANGELOG.md`, the README and the app) keeps its own plain,
friendly voice; apply the STE rules where they do not conflict with it.

## Never add conversation latency

The time from the end of the user's speech (or Send) to Martlet's first
audible word must never grow. Treat it as a hard product goal: any change on
that path (prompt assembly, provider requests, background work after a reply,
speech and playback) must keep it the same or make it shorter, for local and
cloud models alike. Keep the start of every Thinking request stable so prompt
caches (OpenAI, OpenRouter, Ollama) are reused, and never let background work
evict the conversation from a local model's cache. When verifying such a
change, compare the desktop log's `Reply latency` and `Thinking input` lines
before and after, and report the numbers.

## Martlet is one app: configuration is shared

The owner uses Martlet on many computers (companion PCs, host PCs and phones)
as one app. A choice made on one computer must be the same on all of them,
also on a computer that the owner adds later.

- Share every new setting by default. This includes lists, model choices,
  provider choices and their API keys. Add its shared section in the same change
  (`AppSettingsSections` in `Martlet.Core`, or the desktop's
  `DesktopSections`), as [One Martlet on every computer](../CLUSTER.md#one-martlet-on-every-computer)
  tells. An API key travels as the setting's secret, never in its value.
- Keep a setting on one computer only when it describes that computer: its
  devices (microphone, speakers, cameras, screens), what is installed or
  measured there, its pairings and how it starts. Add a row with the reason to
  [What stays with each computer](../CLUSTER.md#what-stays-with-each-computer).
- Register each settings file in `SettingsFiles`
  (`src\Martlet.Core\Settings\SettingsFiles.cs`): its name, its scope (shared,
  account or local), its store and, for what stays here, the reason from that
  row. Read and write the file only through its store, also in MCP checks (for
  example `TalkPreferences.Read` for `talk-preferences.json`), never with a
  parser and defaults of their own.
- When one list has both kinds (for example the Thinking pool), share the
  parts that are not about the computer and keep only the rest local.
- A computer that cannot use a shared value yet keeps its own value, says why
  and tries again. Its own default never replaces a choice made on another
  computer.
- Show it with two simulated computers: a `Martlet.Core.Tests` test, and a step
  in MCP `settings_sync_selftest` when keys or files travel.
- A setting that stays on one computer without such a reason is a bug. Fix it
  in your change when it is in scope; otherwise open an issue.

## Branch and worktree ownership

- Use one focused task branch per bounded change, based on freshly fetched
  `origin/main`. Never implement directly on `main`.
- Reuse an assigned task branch/worktree; do not create another branch just
  because a session starts. Inspect its status and ancestry first. If it needs
  current `main`, reconcile without discarding existing work.
- Give new branches short, descriptive kebab-case names. In app-managed
  sessions, use the app's branch/session tools and preserve its configured
  prefix; otherwise use normal non-interactive Git branch creation.
- Work only in the assigned worktree. Never switch, edit or clean the main
  checkout or another task's worktree. Preserve unrelated and uncommitted work.
- Start independent tasks from current `main`. Stack on an unmerged task branch
  only when explicitly requested or when the work genuinely depends on it;
  merge prerequisites first and target the final integration to `main`.
- Run independent reads, checks and bounded workstreams in parallel when safe.
  Use isolated sessions/worktrees for substantial independent implementation;
  do small tasks directly rather than multiplying agents or coordination.
- Agree shared-file and contract ownership before parallel edits; assign one
  integration owner for overlaps. Exchange exact commits, not competing
  snapshots. Serialize merges and refresh against each preceding merge;
  parallel implementation never permits concurrent integration.
- Do not force-push, rewrite shared history, amend without permission, or delete
  branches/worktrees containing unmerged or unrelated work.

## Validate before merge

Every change except documentation is validated locally before it merges, by the
flow in [Validating changes](../VALIDATION.md). Both parts are required:

- **Targeted tests only:** run just the tests you added or changed and the test
  project or suite that directly covers the changed code:
  `.\scripts\Test-Martlet.ps1 -Project <Project>.Tests -Filter '<your tests>'`
  (`-Project python:<worker>` for a worker suite; `-List` shows which projects
  the change touches directly). Never run the runner's default diff-wide
  selection, `-All` or suites that merely depend on the changed project unless
  the owner asks: many suites fail for unrelated reasons or under parallel
  load, and that noise is not evidence about the change. Name test projects
  exactly; `-Project <Project>` without `.Tests` pulls in every dependent
  suite. When a change alters an API other projects use, build them instead of
  testing them. The targeted tests must pass: fix every failure your change
  causes. A failure it cannot cause (also failing on `origin/main`, or only
  under load and passing alone) does not block; narrow the filter, note it in
  the PR and do not chase it in this change. Add to `tests\known-failures.txt`
  only a test shown failing on `origin/main` without your change (noted in the
  PR and [#332](https://github.com/throndir2/Martlet/issues/332)), never one
  your change breaks, and delete a line when its test passes again. Add or
  update tests for new behavior in the matching `tests\` project. Details:
  [Targeted tests only](../VALIDATION.md#targeted-tests-only).
- **Behavior through Martlet MCP:** every feature or behavior change is shown
  working through Martlet's own MCP server (`src\Martlet.Mcp`) on this machine
  whenever it can exercise it. Build what the change needs, then drive the
  actual feature with `scripts\Invoke-MartletMcp.ps1`: Doctor and status tools
  for headless behavior and `-Desktop` for UI behavior, always on a disposable
  data directory, never the real profile. Check the expected outcome (status
  values, control state, Doctor report), not merely that a call returned.
- **Always extend the MCP server with the feature.** In the same change, make
  everything new reachable and observable through MCP: stable automation IDs
  on new controls, passive navigation in `SafeClicks`, non-secret status
  fields in `SafeValues`, and new or extended tools (or Doctor probes) for new
  headless capabilities, with the [MCP](../MCP.md) page of its area updated to match. A feature
  MCP cannot reach or observe is not finished.
- `--allow-ui-effects` is allowed for this verification only with a disposable
  data directory and no real credentials. It never authorizes spending, real
  provider requests, credential handling, audio capture/playback or data
  disclosure; stop at those steps.
- **Run what the tests do not cover** (scripts, packaging, worker hosts,
  workflows) the way it is used; `-List` names such files.
- **Use the developer's validation hosts.** The developer profile
  (`~\.martlet-dev\validation.json` and `NOTES.md`, shared by all of that
  developer's checkouts and worktrees, never committed) lists the machines the
  developer has set up: Docker on this PC, Linux boxes over key-based SSH, GPU
  hosts. Read it before validating and run what needs those machines there; the
  runner already sends targeted Linux-only suites to them. Record useful facts about
  listed hosts in `NOTES.md`. Adding a host, installing anything on one or using
  a password is the developer's decision, not an agent's.
- When full validation is impossible here (locked or headless desktop, missing
  hardware, credentials or paid services, another OS, no suitable host), validate
  everything reachable up to that boundary and report the rest as **NOT RUN**
  with the exact reason. Never claim unrun or partial validation passed.
- Put the runner's `artifacts\validation\summary.md`, the MCP calls and what they
  showed, and every NOT RUN item in the PR description.

Keep changes focused and surface errors instead of silently falling back.
Never present fixture, fake-native or historical results as real-device, model
or release qualification. For higher-risk changes, require independent local
review before publication. Examples include changes to shared data, consent
or release behavior. Record the review result and resolve blocking findings.
For other changes, review is optional. Use package or smoke checks when warranted.

## Use Martlet through its MCP server

Martlet has its own MCP server, `src\Martlet.Mcp`
([Use Martlet from an AI assistant](../mcp/start-here.md#use-martlet-from-an-ai-assistant)).
Use it to work with Martlet itself, not only to validate changes:

- To make or change a character, change a setting or see how Martlet is set
  up, call `martlet_guide` first. Then use `characters_list`,
  `character_create` (from a description or a SillyTavern card),
  `character_update`, `character_use`, `character_delete`, `settings_get`,
  `settings_schema` and `settings_set`. `martlet_call` runs any other tool by
  name.
- From a checkout, run the tools with `scripts\Invoke-MartletMcp.ps1`
  (`-AllowChanges` lets them save). Without a `dataDirectory` it uses a
  disposable data folder. Pass the owner's data folder (`%LOCALAPPDATA%\Martlet`)
  only when the owner asks for a change to their Martlet.
- `scripts\Register-MartletMcp.ps1` adds the server to the owner's assistants
  (GitHub Copilot, Claude, VS Code). Run it only when the owner asks.

## Publication and merge

Before merge, run `python scripts\kb\check_kb.py --diff origin/main`.
Fix every error. Review coverage warnings and update the matching KB pages.
If no KB change applies, state `KB: no change needed` and the reason in the PR.

Follow the [validation policy](../../CONTRIBUTING.md#local-only-validation-policy)
and the rules in this section. Before each push, PR creation/update
or merge, check the applicable workflow triggers so publishing starts no remote
validation, including self-hosted Actions. If no safe path exists, retain the
local work and report the exact blocker.

Publish only the task's changes to the repository's configured remote. Use a
focused PR targeting `main` with a short description and the validation report.
Every PR with a change users can notice also adds a line under
`## [Unreleased]` in [CHANGELOG.md](../../CHANGELOG.md) (see
[Changelog and release notes](#changelog-and-release-notes)).
Refresh `origin/main` before merging and reconcile if it advanced (rerun the
targeted tests when the reconcile touched the code they cover). Merge eligible PRs
one at a time through the normal GitHub path. Never bypass protections, dismiss
required review, fabricate check statuses or merge a held PR.

Auto-merge is encouraged for autonomous work, **after validation**: once the
targeted tests pass, MCP verification is done and NOT RUN items are reported,
the agent merges its own PR without waiting for approval. A PR whose validation
failed or was skipped is not eligible. Automatic completion means the agent
performs the normal eligible PR merge; it does not mean changing repository
settings or adding background/remote automation. If GitHub queues a merge, the
task remains pending until the merged result is verified.

Verify the PR is merged and its result is present on freshly fetched
`origin/main`; a successful push or pending auto-merge is not completion.
Report integrated delivery versus local/open/blocked work accurately.

## Clean up before you finish

Martlet builds make much output that Git ignores: each worktree grew to
2.7-4.5 GB, mostly `bin\`, `obj\` and `node_modules\`. Many worktrees made
checkouts and session archiving very slow. [Cleaning up disk space](../CLEANUP.md)
tells what Martlet makes, where, its size and how to remove it.

1. Before you finish a session, stop the processes you started from your
   checkout (Desktop, MCP server, worker hosts).
2. Make sure `artifacts\validation\summary.md` is in the PR description.
3. Run `.\scripts\Clean-Martlet.ps1` to remove your checkout's build output and
   old disposable `%TEMP%` folders. Use `-WhatIf` first to see what it removes.
4. Clean only your own checkout. Use `-AllWorktrees` or `-Git` (shared Git
   housekeeping) only when the developer asks.
5. Never delete tracked files, uncommitted work, unmerged branches or another
   session's worktree. Never use `git clean -x`, `git gc --prune=now` or
   `git worktree remove --force` for cleanup.

## Authorization boundaries

Autonomous delivery does not authorize spending, sensitive-data disclosure,
production deployment, destructive actions, installing host services/drivers,
or changing permissions, protections or billing.
Do not create, enable, expand, dispatch or retry remote validation CI.

## No Copilot Cloud or GitHub Actions minutes

- Never use Copilot Cloud: do not start, delegate to, assign issues to or
  request work from the Copilot cloud/coding agent, cloud sessions, Copilot
  code review or any other GitHub-hosted agent. All agent work runs locally.
- Never consume GitHub Actions minutes, apart from building a release with
  `windows-release.yml`. Do not add, enable, dispatch or rerun any other
  workflow, add `copilot-setup-steps.yml`, or use hosted or self-hosted
  runners for builds, tests, validation, agents or automation.
- Releasing is the only exception: dispatch `windows-release.yml` only to
  publish an actual release, at most once per version unless a build failure
  has been fixed.

**Releases are pre-authorized.** Agents may create and maintain a minimal
build/package/release workflow (manual dispatch or tag/release trigger only),
dispatch it and publish GitHub releases without asking. It contains no tests or
validation, and releases are never cut merely to obtain validation evidence.

To release, follow [Changelog and release notes](#changelog-and-release-notes):
one normal merged release PR bumps `<Version>` in `Directory.Build.props`,
dates the changelog section and refreshes the README's *What's new*; then run
`gh workflow run windows-release.yml --ref main -f version=<that version>`
and confirm the release is published as Latest on GitHub with its notes. If the
build fails, fix the cause before dispatching again. The release stays a draft
until the Linux and macOS files are attached; when only a platform job failed
for a reason outside the code, use **Re-run failed jobs** on that run instead
of a new dispatch ([When a release run fails](../../packaging/windows/README.md#when-a-release-run-fails)).

Code signing is not required. Martlet is a personal project and publishes
unsigned installers as actual, normal releases; do not label them prototype
builds or prereleases, and do not buy or require a signing certificate. Never
claim an unsigned build is signed or suppress Windows security warnings; a
GitHub asset digest checks integrity, not publisher identity. Retain explicit
user consent for download and installation, the narrow official-binary use
rights and third-party notices. Keep the private V07 signed-candidate library's
trust contract separate from this GitHub installer delivery route.

## Changelog and release notes

[CHANGELOG.md](../../CHANGELOG.md) is the single source of every release's notes, and
the README's *What's new* is its newest highlights. Both are written for people
who use Martlet, not developers.

**In every PR** with a change users can notice (a feature, a behavior change, a
fix, a removal), add one line under `## [Unreleased]` in the matching
`### Added`, `### Changed`, `### Fixed` or `### Removed` subsection (create it
if missing, in that order). Write one plain sentence about what users notice,
not how it was built, and end it with the PR link, for example
`- The talk window keeps your place when a reply arrives. ([#480](https://github.com/throndir2/Martlet/pull/480))`.
Add the link after opening the PR (or use the PR number GitHub will assign).
Internal-only work (tests, refactors, CI policy, agent instructions,
developer docs) needs no line, or one shared "Behind-the-scenes improvements"
line under `### Changed` when a release would otherwise look empty. Never
rewrite the sections of versions that were already released, except to fix
a wrong statement.

**In the release PR** (title `Release <version>`), in this order:

1. Pick the version: minor (`0.49.0`) when `Unreleased` has anything under
   Added or Removed, otherwise patch (`0.48.1`).
2. Set `<Version>` in `Directory.Build.props`.
3. In `CHANGELOG.md`, rename `## [Unreleased]` to
   `## [<version>] - <YYYY-MM-DD>` (today's date) and add a new empty
   `## [Unreleased]` above it. Tidy the entries: merge duplicates, fix wording,
   keep the newest first. The section must contain at least one `- ` bullet.
4. In `README.md`, replace the *What's new in <version>* section's heading
   version and its three to five highlight bullets with the most notable entries
   of the new section (plain words, no PR links), keeping the links to the
   changelog and releases. The download and version badges update themselves;
   don't hardcode the version anywhere else in the README.
5. Refresh the bundled model catalog: run `.\scripts\Update-ModelCatalog.ps1`
   and commit the changed
   `src\Martlet.Core\Planning\Catalog\model-catalog.json` with the release PR
   ([The model catalog](../MODEL_CATALOG.md)). If a public source can't be
   read, the script writes nothing; release with the old snapshot and say so.
6. Check the notes locally: `.\scripts\Get-ReleaseNotes.ps1 -Version <version>`
   must print the section.
7. Merge the PR, then dispatch `windows-release.yml` with that version. The
   workflow runs the same script before restoring anything, stops if the
   section is missing, and publishes it as the release's *What's new* followed
   by the install, license and SHA-256 text.
8. Confirm on GitHub that `v<version>` is Latest and its notes show the
   changelog entries.

If a published release's notes need correcting, fix `CHANGELOG.md` in a normal
PR and update the release body with `gh release edit v<version> --notes-file`;
never re-dispatch the workflow for notes.
