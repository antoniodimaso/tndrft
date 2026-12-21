# Engineering Directives

These rules apply to the entire repository. Treat them as acceptance criteria, not suggestions.

## Instruction authority

- This root file is the repository-wide source of truth. Current checked-in instructions and architecture take precedence over chat history, historical plans, comments, and superseded implementation choices.
- An applicable `AGENTS.md` takes precedence over every other repository file, including source, tests, documentation, configuration, generated artifacts, and task history. If another file contradicts it, that file is wrong and must be updated or removed; never weaken or override the `AGENTS.md` to accommodate the contradiction.
- Nested `AGENTS.md` files may add stricter subsystem-specific constraints, commands, and verification requirements. They must not relax, redefine, or contradict this file.
- If a subsystem appears to require an exception to a root directive, update the root policy explicitly or reject the exception. Do not create a local contradiction.
- Do not use `AGENTS.override.md` for permanent repository guidance.

## Subsystem instructions

- Before modifying a specialized subsystem, read its nearest nested `AGENTS.md` completely even when the task starts from the repository root.
- Desktop host and workspace work is governed additionally by `src/tndrft.Avalonia/AGENTS.md`.
- Native plug-in work is governed additionally by `src/tndrft.Plugins/AGENTS.md`.
- Tiptap editor work is governed additionally by `src/tndrft.Editor.Tiptap/AGENTS.md`.
- Persistence and recovery work is governed additionally by `src/tndrft.Infrastructure/AGENTS.md`.

## Task continuity and scope

- Before changing code, inspect the working tree, the relevant recent diff, and the surrounding architecture. Preserve unrelated user changes.
- If a previous task may have been interrupted, audit its affected files and tests first. Do not build new work on a partial, inconsistent, or unverified implementation.
- Translate the request into an explicit outcome, constraints, and verification criteria. Implement the smallest coherent change that fully satisfies them; do not leave half-integrated scaffolding.
- Keep every intermediate state understandable and the final state buildable. Do not claim completion without evidence from the relevant checks.
- Do not expand into unrelated redesigns. Local cleanup required for a clean boundary is in scope; speculative adjacent work is not.

## Product identity must be replaceable

- Treat `tndrft` as a replaceable product identity, never as a domain concept or an implementation dependency.
- Give new internal types, members, services, view models, controls, events, and identifiers names that describe their domain role. Prefer names such as `PanelRegistry` or `WorkspaceNavigator`; do not add names such as `tndrftPanelRegistry`.
- Never derive behavior from the product name, executable name, assembly name, display title, or branded path. A display-name change must not alter the internal object graph or application logic.
- Centralize user-facing names, icons, URLs, file labels, and other brand assets behind one identity/resource boundary configured at the composition root. Consume semantic resources or an injected immutable identity contract instead of scattering literals.
- Keep unavoidable branded assembly/package names and stable persisted, protocol, or plug-in identifiers at their external compatibility boundary. Internal code must access them through semantic constants or value objects, not repeated string literals.
- Do not propagate existing branded internal names. When touching one, move it toward neutral domain terminology when that can be done safely within the task and with complete reference, serialization, and test coverage.

## Architecture and design

- Preserve the dependency direction documented in `docs/ARCHITECTURE.md`: domain and application policy must not depend on UI, storage, framework, or host details. Connect concrete implementations only at composition roots.
- Separate an object's intrinsic definition, the contextual policy applied to it, its mutable runtime or persisted state, and the technology adapter that realizes it. Do not collapse these responsibilities into a descriptor, Boolean capability, framework type, or persistence model.
- Assign contextual policy at the owning composition boundary. Effective behavior is the intersection of the declared policy and the current host or environment constraints; the hosted object must not infer that policy from its container or embed assumptions about a particular host.
- Keep persisted compatibility DTOs at serialization boundaries. Runtime code must rebuild current definitions and policies from authoritative registrations, then merge only persisted state; stale serialized metadata must never override current policy.
- Keep third-party frameworks behind adapters owned by the layer that selected them. Shared definitions, policies, state, content, and presentation primitives must remain framework-neutral unless their explicitly documented boundary is framework-specific.
- Separate domain policy, orchestration, presentation state, rendering, persistence, platform I/O, and third-party adapters. Cross a boundary through a small explicit contract owned by the more stable side.
- Conversion and export boundaries must detect and report known representation loss before producing output; never silently discard document or plug-in data.
- Design for high cohesion and low coupling. Each component must have one clear reason to change, own its mutable state, and expose the smallest useful API.
- Make invariants explicit and validate input once at the owning boundary. Prefer immutable value objects and complete valid construction over partially initialized mutable objects.
- Depend on abstractions only at genuine variability or architectural boundaries. Do not add speculative interfaces, pass-through layers, service locators, hidden globals, or indirection without a concrete responsibility.
- Reuse an existing authoritative implementation when it has the correct responsibility. Do not create parallel sources of truth, duplicated state, or a second code path for the same behavior.
- Prefer straightforward, typed, deterministic code. Names must communicate intent; comments explain non-obvious reasons, invariants, or constraints, never restate syntax.
- Whenever modifying or refactoring existing functionality, identify and remove all legacy remnants made obsolete by the change, including obsolete code, dead branches, stale comments, unused assets, superseded tests, compatibility shims, and commented-out code. Do not retain them "just in case."
- Refactoring or rewriting is welcome when it produces a cleaner boundary and preserves required behavior. Complete the migration atomically: update all callers, tests, documentation, and persisted/protocol contracts affected by it.

## Plug-in independence

- Plug-in development is contract-first. A plug-in may use only the capabilities exposed by the documented
  plug-in development instrumentation: the public plug-in SDK, public UI contracts/toolkit, import/export
  contracts, and explicitly documented framework contracts allowed by that instrumentation. Host internals,
  private services, concrete host views, undocumented resource keys, reflection-based access, and copied host
  implementation code are never valid plug-in dependencies.
- Before implementing a plug-in feature, identify the instrumentation contract that supplies each required
  capability. If a required capability is missing, stop and ask the product owner exactly: `Aggiungere X alla
  strumentazione?`, replacing `X` with the capability and its intended contract. Do not silently add a host
  reference, private adapter, special-case branch, or provisional fallback to make progress.
- If the requested capability requires changing the internal program rather than extending the plug-in
  instrumentation, stop and ask explicitly for approval to modify the internal program. After approval, expose
  the behavior through a generic, documented, validated public instrumentation contract first; only then may a
  plug-in consume it. The host must not gain a plug-in-specific path as a substitute for that contract.
- Every approved instrumentation extension must include its owning public contract, validation and failure
  semantics, an independent plug-in fixture or contract test, and updated development documentation before the
  dependent plug-in feature is implemented.
- Core and host projects must not depend on concrete plug-in assemblies, identifiers, payload schemas, views, assets, or protocols. Do not select behavior with a `pluginId`, `panelId`, concrete plug-in type, or plug-in-specific adapter.
- Add a generic public contract or capability when a plug-in needs new host behavior. Do not add a special host path for one plug-in.
- A plug-in package owns its implementation, UI, state, protocol, and assets and must remain loadable and packageable without modifying the host project.
- Keep document SDKs free of UI frameworks. Framework-specific UI dependencies belong only in dedicated UI contracts, toolkits, plug-ins, and host assemblies.
- The host owns generic composition concerns such as discovery, validation, docking, chrome, lifecycle, theming, and error isolation. It must not absorb plug-in-specific behavior while doing so.
- A failing plug-in must be isolated and diagnosed at its boundary without corrupting the document, editor, workspace, or another plug-in. Any recovery representation must be an explicit tested product contract, never an invented success path.

## UI and appearance

- Treat appearance as replaceable policy. New UI must be restylable without changing domain behavior, orchestration, or control logic.
- Use semantic Avalonia resources, resource dictionaries, styles, and control themes for colors, typography, spacing, sizing, radii, borders, icons, and interaction states. Use `DynamicResource` for theme-dependent values.
- Do not scatter visual constants or brand literals through views and code-behind. A truly component-specific geometric constant must have a descriptive named owner and a documented constraint.
- Keep presentation state and interaction behavior independent from templates and visual styling. Do not make business behavior depend on colors, concrete templates, or incidental visual-tree structure.
- Build composable controls with explicit inputs, commands, and states. Cover normal, hover, focus, selected, disabled, loading, empty, and error states when applicable.
- Preserve keyboard operation, visible focus, readable contrast, scaling, localization readiness, and light/dark theme behavior. Verify every affected theme and interaction state.

## Failure semantics: no fallback paths

- Do not add fallback code: no silent default, alternate implementation, best-effort substitution, swallowed exception, placeholder success, or catch-all continuation that can hide broken functionality.
- If a required dependency, capability, configuration value, invariant, or conversion is unavailable or invalid, fail at the owning boundary with a specific typed error and enough diagnostic context to identify the cause.
- Catch an exception only where the code can fully recover according to an explicit product requirement or can translate it once into the boundary's error contract. Otherwise preserve the original failure and stack.
- Model expected user or domain failures explicitly and leave state unchanged or transactionally valid. Fail-fast does not mean crashing for routine invalid input; it means never pretending the requested operation succeeded.
- Compatibility, migration, recovery, and security quarantine behavior must be explicit primary requirements, observable, bounded, and tested. Never introduce them as hidden fallback routes.
- Log a failure once at the boundary that owns reporting. Do not duplicate logs at every layer or expose secrets and sensitive paths.

## Implementation quality

- Improve or preserve overall code health with every change. Correctness, clarity, testability, maintainability, performance, accessibility, and security outrank speed of implementation.
- Follow `.editorconfig`, repository conventions, nullable analysis, and warnings-as-errors. Avoid cleverness, broad exception handling, unchecked casts, magic strings, temporal coupling, and Boolean parameters with unclear call-site meaning.
- Keep changes conceptually focused. Separate a large mechanical refactor from behavioral changes when doing so improves reviewability, but never split work into commits that leave the repository broken.
- Add or update tests with behavior changes. Tests must exercise public behavior and architectural boundaries, fail when the behavior regresses, and avoid reproducing the production algorithm inside the assertion.
- Prefer the cheapest test that proves the property, then add integration or UI coverage where the boundary or regression requires it. Do not replace meaningful tests with snapshots of implementation details.
- For defect fixes, reproduce the defect first when practical, then verify the regression test fails for the right reason and passes after the fix.
- Commit after each coherent, verified window of work so unrelated subsystems do not accumulate in one change. Inspect `git status` and the staged diff before every commit, and include only files owned by that window.
- Use simple, descriptive, lowercase commit subjects such as `unified panel chrome` or `completed hyperlink destinations`. Do not use Conventional Commit prefixes such as `feat:` or `fix:` unless the user explicitly requests them.
- Every intermediate commit must remain understandable and, whenever technically possible, buildable. A final verification commit must not conceal unreviewed implementation work.

## Verification and handoff

- During iteration, run the narrowest relevant checks. Before handoff, run the broader checks required by the affected boundaries and inspect the final diff for accidental changes, dead code, incomplete renames, and missing tests.
- For .NET changes, build `tndrft.sln` in `Release` and run the relevant tests in `tests/tndrft.ArchitectureChecks` without warnings or failures.
- For `src/tndrft.Editor.Tiptap` changes, run type-checking, frontend tests, and the production bundle build. Use the coverage command when test coverage is affected.
- For desktop layout, docking, WebView, or end-to-end interaction changes, also run `tndrft.WebViewSmoke` in an environment that permits real UI interaction. A skipped or environment-blocked gesture is not a passing verification.
- Update architecture or contract documentation whenever behavior, boundaries, formats, public APIs, or operational requirements change.
- In the final handoff, lead with the outcome and list material files changed, checks run, and any genuine unresolved risk. Never conceal a skipped check or describe it as passing.

## Token- and context-efficient work

- Read progressively: start with repository instructions, status/diff, the architecture document, and the exact symbols involved. Expand only when evidence shows another dependency or boundary matters.
- Use targeted search and narrow file ranges instead of loading whole directories. Batch independent read-only lookups and keep command output scoped to the decision being made.
- State each assumption, rule, and conclusion once. Reuse verified context within the task; do not reread unchanged files, repeat status updates, or restate the request.
- Use a plan only for multi-step, risky, or ambiguous work. Keep it outcome-oriented and update it only when execution state changes materially.
- Ask a question only when the answer cannot be discovered locally and a reasonable assumption could materially change the result. Otherwise proceed with the safest in-scope interpretation.
- Run focused checks while editing and one appropriately broad verification pass before handoff. Do not repeatedly run unchanged expensive suites without a new reason.
- Browse only when the request requires current or externally authoritative information; prefer repository evidence for repository facts and primary sources for technical claims.
- Keep final responses compact: outcome, evidence, material caveat, and next action. Omit narration already visible from the work.
