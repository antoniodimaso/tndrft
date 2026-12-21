# Native Plug-in Directives

These instructions inherit the repository-root `AGENTS.md`. They add native plug-in constraints and must never weaken or contradict the root directives.

## Package independence

- Use only the plug-in development instrumentation made public for package authors: `tndrft.Plugin.SDK`,
  `tndrft.Plugin.UI.Contracts`, the documented import/export contracts, the public UI toolkit, and framework
  contracts explicitly listed by those packages. Do not consume host internals, private Avalonia resources,
  concrete host services, copied host controls, reflection, or undocumented behavior.
- At the start of every new plug-in feature, map each required capability to one of those public contracts. If
  the instrumentation does not provide it, stop and ask the product owner exactly `Aggiungere X alla
  strumentazione?`, naming the missing capability and proposed contract. Do not implement a private workaround,
  add a host reference, or introduce a plug-in-specific host branch.
- If the feature requires an internal program change, ask the product owner for explicit approval before any
  implementation. Once approved, the capability must be generalized, documented, validated, and exposed through
  the public plug-in instrumentation so other plug-ins can use the same contract; the plug-in may consume it only
  after that boundary exists.
- An instrumentation change is incomplete until its public contract, typed failure behavior, independent fixture
  coverage, and author-facing documentation are present. A dependent plug-in must not land against an implicit or
  partial contract.
- Every plug-in must remain an autonomous package loadable without source changes, project references, identifiers, adapters, or asset copies in the host.
- Depend only on the relevant public SDK, UI contracts, import/export contracts, public UI toolkit, and explicitly required framework packages. Do not reference Domain, Application, concrete host assemblies, Dock.Avalonia, or another plug-in implementation.
- Communicate with the host exclusively through declared contributions, `PluginContext` capabilities, versioned payloads, and public contracts. Request a generic contract extension instead of bypassing a boundary.
- Keep each plug-in's views, presentation state, lifecycle coordinator, editor protocol, web bundle, images, styles, and other assets inside its own package.
- Do not move plug-in behavior into the host for convenience. Host adapters may translate only generic contracts and must not recognize this plug-in's identifiers or payload schema.

## State, failures, and UI

- Treat persisted plug-in payloads as versioned public data. Validate at the plug-in boundary and preserve unknown or temporarily unavailable content according to the current SDK contracts.
- Isolate provider, panel, projection, and command failures. Report enough diagnostic context to identify the contribution without crashing or corrupting unrelated host state.
- Use shared semantic UI primitives and theme resources instead of recreating link buttons, empty states, search headers, disclosure controls, or visual constants locally.
- For sizeable lists and trees, preserve keyed item identity, update changed entries rather than rebuilding every control, and use virtualization where the chosen Avalonia control supports it.

## Verification

- Test contributions through public contracts and include lifecycle or editor-generation regressions when behavior spans panel visibility or WebView recreation.
- Run the generic packaging workflow after changing assembly references, manifests, editor assets, native resources, or package layout. Verify the resulting package without adding a host reference to it.
