# Infrastructure Directives

These instructions inherit the repository-root `AGENTS.md`. They add persistence and recovery constraints and must never weaken or contradict the root directives.

## Persistence safety

- Bound package size, record size, expanded data, asset count, path handling, and resource consumption before rehydrating a project. Validate checksums, inventories, schemas, plug-in requirements, and domain invariants before publishing loaded state.
- Write through a validated temporary artifact and replace the destination atomically. Preserve the original until the new artifact is complete, durable, and successfully reopened when the operation requires round-trip verification.
- Keep recovery behavior explicit, deterministic, observable, and tested. Do not silently reinterpret corrupt, incomplete, unsupported, or newer data as a valid empty or downgraded project.
- Avoid caller-context assumptions and synchronous blocking in application I/O. Honor cancellation without leaving partially published output or deleting the last valid recovery source.

## Compatibility and migration

- Add compatibility code only for an explicit current product requirement with a documented support and removal policy. Do not add speculative readers, writers, aliases, or shims.
- When an authorized purge requires migration, use a separate purpose-built one-time tool: inventory only the authorized inputs, create backups, validate semantic equivalence, write to an explicit output location, and never modify the source in place.
- Do not hardcode personal paths or machine-specific locations. Obtain every migration target and output boundary explicitly.
- After an approved compatibility window ends, remove its runtime reader, writer, DTOs, branches, assets, comments, and superseded tests completely, then add a guardrail preventing accidental reintroduction.
- Do not claim that the runtime is v12-only while the checked-in architecture and implementation still support another format. Current repository instructions and documented behavior remain authoritative until an independently verified purge changes them atomically.
