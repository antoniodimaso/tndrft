# Contributing

Contributions should be focused, tested, and compatible with the current document format unless a migration is included.

## Setup

Install the .NET 10 SDK and Node.js 22 or newer.

Run the frontend verification from `src/MERD.Editor.Tiptap`:

```text
npm ci --no-audit --no-fund
npm run typecheck
npm test
npm run build
```

Run the .NET verification from the repository root:

```text
dotnet restore MERD.sln
dotnet build MERD.sln -c Release --no-restore
dotnet test tests/MERD.ArchitectureChecks/MERD.ArchitectureChecks.csproj -c Release --no-build
```

## Before submitting

- Keep domain, application, presentation, infrastructure, and UI responsibilities separate.
- Preserve unknown document data and fail explicitly when content cannot be represented.
- Add a regression check for behavior changes.
- Run the verification commands above.
- Keep user-facing text concise and descriptive.

Use clear commits and explain compatibility or security effects in the pull request.
