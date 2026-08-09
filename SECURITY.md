# Security policy

## Supported version

Security fixes target the latest code on `main` until stable releases begin.

## Reporting

Report vulnerabilities through GitHub private vulnerability reporting or a private security advisory. Do not disclose unresolved vulnerabilities in public issues.

Include the affected version, impact, reproduction steps, and any suggested mitigation. Reports are acknowledged as soon as practical.

## Plug-ins

MERD plug-ins are trusted code, not sandboxed extensions. Only enable packages from sources you trust. See [docs/PLUGIN_SECURITY.md](docs/PLUGIN_SECURITY.md).

External packages are fingerprinted and loaded from a verified, fingerprint-addressed cache. A changed source package must be trusted again.

## Local data

MERD's core storage writes documents, recovery snapshots, caches, and diagnostics to the local machine. Trusted plug-ins can access this data with the current user's permissions. Diagnostic logs redact known user and temporary paths and use bounded retention. Exported files are outside MERD's storage controls.
