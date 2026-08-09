# Current limitations

- Windows is the validated desktop platform. macOS and Linux builds are not yet verified through manual application testing.
- External plug-ins run in the MERD process with the current user's permissions. Install only trusted packages.
- A save rewrites the `.merd` package. Immutable assets are not duplicated in snapshots, but very large documents still incur document serialization and package I/O.
- The editor bridge transfers bounded snapshots rather than document operations. Asset data is chunked and converted to blob URLs in the web runtime.
- Markdown and PDF cannot represent every MERD or plug-in feature. MERD reports known losses before export.
- Automated tests exercise the bridge components, but full WebView lifecycle testing remains platform-dependent.

These constraints are compatibility and scope decisions for the current 0.x format. Changes to persistence or plug-in isolation require an explicit migration and compatibility plan.
