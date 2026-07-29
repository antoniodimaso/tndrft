# Validation status

The project includes a structural validator in `tools/validate_project.py`, unit tests, a Windows build script, and a GitHub Actions workflow.

## Completed in the generation environment

- XML validation for XAML, project files, props, and app manifest;
- JSON validation;
- C# lexical delimiter validation (strings/comments/brackets);
- project-reference validation;
- ZIP/package validation for the sample `.merd` document;
- source-tree and required-file checks.

## Environment limitation

The generation environment is Linux and does not include the .NET SDK or the Windows Desktop/WPF runtime. A real WPF compilation and interactive launch therefore could not be executed here. On Windows, run `build.ps1`; the included GitHub Actions workflow performs restore, build, tests, and a self-contained `win-x64` publish.
