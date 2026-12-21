# Standing constraints

Re-verify these against the current commit and GitHub state. They are working constraints from the 2026-12-21 checkpoint, not a ratified plan amendment.

## Product

- Build Andreja on .NET. Do not introduce a second application runtime for the core product.
- Measure operations with content-suppressed OpenTelemetry. Do not put task text, prompts, responses, tokens, credentials, or connector content into telemetry.
- Be AI-first at the tool boundary. MCP is the current allowlisted tool protocol (`McpClientToolCatalog`). Do not adopt A2A unless the user explicitly asks for agent-to-agent delegation. A second product exposing MCP is not A2A.
- Trip planning, itineraries, reservations, travel documents, family trip collaboration, and trip loyalty belong to Jamula/Travel. Andreja keeps tasks and links only. A link is not sharing authorization. See Andreja #335 and Jamula/Travel #2.
- D1, owner-only decryption versus sharing, stays open until Cyrus records it. Do not invent a sharing exception. Do not implement Group Travel in Andreja.
- The local loop was proved on `8372845ea9bc411488a6358ff9e455bf5ee1af05`. Re-verify before calling it current. The next Andreja outcome is the daily-driver gap, not M03–M15.

## Governance

- `docs/plan.md` and accepted ADRs remain authoritative. Proposed ADRs, including ADR 0012, are not accepted.
- Closing an issue or merging a pull request does not exit a phase, approve publication, or accept residual risk.
- Human gates (#6, #260, #261, #314, and every `.99` gate) stay open until the named human decides.
- Publication is owned by #158. Closure of #93 did not approve publication.
- Update the README progress chart and `ReadmeProgressGanttMarkers` together. Contract-only merges do not move the chart.
