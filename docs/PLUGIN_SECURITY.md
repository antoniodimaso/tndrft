# Plug-in security

MERD plug-ins can execute .NET and JavaScript code with the current user's permissions. They are not sandboxed.

External packages are disabled by default. Enabling one records a package fingerprint. MERD copies and verifies the package in a fingerprint-addressed cache before loading it. Modified source packages require trust again after restart.

Declared capabilities describe integration points but do not restrict operating-system access. A plug-in can access the filesystem, network, and process resources available to MERD.

Before enabling a plug-in:

- Verify its source and publisher.
- Review `plugin.json` and packaged files.
- Keep a backup of important documents.

Remove untrusted packages from the local MERD plug-in directory and restart the application.
