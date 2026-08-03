# Contributing

Contributions should be focused, tested, and compatible with the current document format unless a migration is included.

## Setup

Install the .NET 10 SDK and Node.js 22 or newer. Run the frontend type check and build before building the solution.

## Before submitting

- Keep domain, application, presentation, infrastructure, and UI responsibilities separate.
- Preserve unknown document data and fail explicitly when content cannot be represented.
- Add a regression check for behavior changes.
- Run the verification commands in [README.md](README.md).
- Keep user-facing text concise and descriptive.

Use clear commits and explain compatibility or security effects in the pull request.
