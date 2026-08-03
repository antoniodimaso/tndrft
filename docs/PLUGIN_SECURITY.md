# Plug-in security

MERD plug-ins can execute .NET and JavaScript code with the current user's permissions. They are not sandboxed.

External packages are disabled by default. Enabling one records a package fingerprint; modified packages require trust again after restart.

Before enabling a plug-in:

- Verify its source and publisher.
- Review `plugin.json` and packaged files.
- Keep a backup of important documents.

Remove untrusted packages from the local MERD plug-in directory and restart the application.
