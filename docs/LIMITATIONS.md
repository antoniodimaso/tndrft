# Current limitations

- Windows is the validated desktop platform. macOS and Linux builds are not yet verified through manual application testing.
- External plug-ins run in the MERD process with the current user's permissions. Install only trusted packages.
- The first save of a v11 package is a complete v11-to-v12 conversion. Later v12 saves append changed page/metadata records, while compaction periodically rewrites a clean package. Full legacy snapshots and exports still materialize the complete document by design.
- The editor bridge transfers bounded snapshots rather than document operations. Asset data is chunked and converted to blob URLs in the web runtime.
- The editor still transfers a complete changed page to the WebView. Navigation avoids that snapshot request for a clean page and reuses recent page payloads, but the first load of a page remains proportional to its content size.
- Markdown and PDF cannot represent every MERD or plug-in feature. MERD reports known losses before export.
- Automated tests exercise the bridge components. Full WebView lifecycle and pointer-gesture testing
  remains platform-dependent and must run in an environment that permits native WebView interaction.
- SDK 4.0 intentionally removes source and binary compatibility shims for SDK 3 and earlier. Existing plug-ins must
  be rebuilt against the new contracts; persisted plug-in IDs, payloads, and assets remain unchanged.
- Plug-in appearance settings are exposed only for native panels or explicitly declared editor surfaces.
  Plug-ins without visual UI do not receive a customization tab.

These constraints are compatibility and scope decisions for the current 0.x
format. Changes to persistence or plug-in isolation require an explicit
migration and compatibility plan. Invalid required configuration, theme resources,
editor envelopes, or package records now fail with typed diagnostics rather than
silently selecting a fallback.
