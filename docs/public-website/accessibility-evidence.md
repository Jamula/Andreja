# Local public-site accessibility evidence and review gate

**Artifact:** `Andreja.PublicSite` private/noindex local field guide  
**Version scope:** `local-v2`  
**Evidence status:** AUTOMATED CHECKS AVAILABLE; MANUAL REVIEW NOT RUN  
**Publication/conformance status:** BLOCKED

This record does not claim WCAG 2.2 AA conformance. It defines the exact local
evidence boundary and the manual review required before any future publication
decision. The generator and loopback adapter remain product-data-free,
authentication-independent and local-only.

## Automated evidence

The following evidence is executable from a clean checkout and must pass for the
exact generated artifact:

```powershell
dotnet build src\Andreja.PublicSite\Andreja.PublicSite.csproj --configuration Release
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- build src\Andreja.PublicSite\Content src\Andreja.PublicSite\Content\local.config.json artifacts\public-site
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- verify artifacts\public-site
dotnet run --project src\Andreja.PublicSite --configuration Release --no-build -- check-publication-gate artifacts\public-site
node --test scripts\public-website\local-preview.test.mjs
node scripts\public-website\validate-local-site.mjs artifacts\public-site
```

The browser validator checks every chapter at 320, 768 and 1280 CSS pixels for
horizontal overflow, exactly one `h1`, the labelled `main` landmark, `lang`,
named interactive controls, skip-link focus, keyboard search/result activation,
Escape recovery, live status and no-result behavior. It also inspects no-JavaScript
fallback, CSP/noindex headers, app-route absence, same-origin-only requests,
cookies and browser persistence. Failures are blockers, not known-pass
substitutions.

## Manual review required before launch

Manual review is **NOT RUN**. A later reviewer must bind this checklist to the
exact release commit, artifact digest, operating systems, assistive technologies,
browser versions, date and reviewer:

| Review | Required observation | Current result |
| --- | --- | --- |
| Keyboard-only | Complete every route with predictable order and visible focus; no keyboard trap; skip link lands in main content | NOT RUN |
| Screen reader | Announce page title, headings, landmarks, current chapter, search label/help/status, results and changed-page state without missing or duplicate names | NOT RUN |
| Zoom and reflow | Review 200% and 400% zoom, 320 CSS-pixel reflow, text spacing and enlarged text; retain content and controls | NOT RUN |
| Visual contrast and cues | Verify normal/large text, focus, states and dark/forced-color modes; do not depend on color alone | NOT RUN |
| Error and recovery | Exercise search no-match, disabled JavaScript, stale/expired artifact, unavailable route and preview rejection with comprehensible recovery | NOT RUN |
| Timing and motion | Confirm no time-limited interaction except stale-artifact denial and no motion dependency; preserve reduced-motion behavior | NOT RUN |
| Structure and language | Check heading order, meaningful links, consistent navigation, English language declaration and plain-language limitations | NOT RUN |
| Shared or assistive device | Verify status does not disclose a private route and the local-only/privacy wording remains understandable outside a standard mouse workflow | NOT RUN |

## WCAG 2.2 AA mapping

The automated suite provides only partial evidence for WCAG 2.2 AA. Manual checks
must cover at least 1.1.1, 1.3.1, 1.3.2, 1.3.5, 1.4.3, 1.4.4, 1.4.10, 1.4.11,
2.1.1, 2.1.2, 2.4.1, 2.4.2, 2.4.3, 2.4.4, 2.4.6, 2.4.7, 2.4.11, 2.5.8, 3.1.1,
3.2.3, 3.2.4, 3.3.1, 3.3.2, 3.3.3, 3.3.7, 4.1.2 and 4.1.3. A criterion not
applicable to the artifact must carry a reviewer rationale; it is never silently
omitted.

## Correction and expiry

Any content, CSS, JavaScript, generator, route, header or browser-path change
invalidates affected evidence and requires rerun. A reviewer records failures,
affected route/version, severity, workaround, owner, corrective commit and
retest; no blocker can be converted to a known limitation for conformance
purposes. This local-v2 record expires 2027-03-06 and must be reviewed earlier on
material change. Expiry or missing manual evidence keeps publication blocked.
