# Plug-in security

Typendraft plug-ins can execute .NET and JavaScript code with the current user's permissions. They are not sandboxed.

External packages are disabled by default. Enabling one records a package fingerprint. Typendraft copies and verifies the package in a fingerprint-addressed cache before loading it. Modified source packages require trust again after restart. Manifest validation requires SDK major version 7. SDK 6.x and earlier packages are rejected explicitly and are never loaded through a compatibility shim.

Declared capabilities describe integration points but do not restrict operating-system access. A plug-in can access the filesystem, network, and process resources available to tndrft. The host owns discovery, validation, docking, lifecycle, theming, and error isolation, while each plug-in owns its implementation, protocol, state, and assets.

Before enabling a plug-in:

- Verify its source and publisher.
- Review `plugin.json` and packaged files.
- Keep a backup of important documents.

Remove untrusted packages from the local Typendraft plug-in directory and restart the application. Quarantined
content is retained through the explicit `PluginRecoveryRepresentation` contract so a failed plug-in does
not corrupt the document or become a silent success path.
