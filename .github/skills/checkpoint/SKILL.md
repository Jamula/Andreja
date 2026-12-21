---
name: checkpoint
description: 'Reassess Andreja progress and update the execution record. Use when the user asks for a checkpoint, remaining-work review, milestone or issue reconciliation, progress Gantt update, failing-CI repair, dependency or security triage, or a retrospective before more implementation.'
---

# Andreja checkpoint

A checkpoint records what is true now. It is not permission to build the rest of the vision, accept an ADR, amend the ratified plan, close a human gate, or claim a phase exit.

Load [references/standing-constraints.md](references/standing-constraints.md) before changing docs, milestones, or issues. Load [references/retrospective.md](references/retrospective.md) only when writing the retrospective.

## Order

Do these in order. Stop and report if a later step would hide an earlier blocker.

1. **Remaining work.** List open milestones, open issues, and open pull requests. Group by milestone. Separate human gates, evidence gaps, and code that is actually unbuilt. A closed issue, merged contract, or green test run is not an outcome.
2. **Progress reassessment.** Name the last end-to-end outcome and the commit that proved it. Recommend the next slice only if it finishes a usable loop. Recommend cutting or deferring work that another repository owns, that conflicts with an open decision, or that produces activity without a user outcome.
3. **Organization instructions.** Read Jamula `.github` instructions, this repo's `.github` instructions, `AGENTS.md`, and `copilot-instructions.md` if they exist. If they conflict with this skill, follow the higher-priority instructions and record the conflict. Adjust this checkpoint's plan. Do not silently override them.
4. **Docs.** Update the README progress chart in the same change that records a closed milestone or significant end-to-end progress. Update `DocsConsistencyChecker.ReadmeProgressGanttMarkers` in the same change. Do not edit `docs/plan.md`, accepted ADR bytes, or the status-artifact hash table unless the user explicitly re-ratifies. Do not redraw the architecture diagram unless a trust boundary, store, flow, or extension contract changed; if it did, regenerate it with the documented checker.
5. **Milestones.** Update GitHub milestone descriptions so they match the execution cut. Do not mark a milestone closed unless its human gate is actually decided.
6. **Issues.** Update titles, bodies, and comments so open issues match where the code lives. Close an issue as not planned only when the work moved or was explicitly cut, and say where it went. Do not close a decision issue because a document merged.
7. **Package, security, and quality.** Review Dependabot, failing checks, NuGet audit, and SAST. File an issue for each real unresolved finding. Fix failing CI when the fix is in scope and does not weaken a gate. Do not treat a dependency bump as product progress.
8. **Retrospective.** Write what produced activity without an outcome, what to stop, and the single next finish line. Use the retrospective template.

## Done means

- The README chart, milestone text, and issue state agree.
- The docs consistency check passes.
- Failing CI that this checkpoint touched is green, or the remaining failure is named.
- The retrospective names one next outcome, not a catalog of parallel contract work.
