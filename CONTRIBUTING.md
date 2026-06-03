# Contributing to Vigilance Sentinel

Thank you for considering contributing to Vigilance Sentinel.

## Prerequisites

- .NET 8.0 SDK or later
- Git

## Getting Started

1. Fork and clone the repository
2. Build: `dotnet build`
3. Run tests: `dotnet test`

## Branch Model

- `main` - stable release branch
- `dev` - integration branch for development
- Feature work goes on `feature/description` branches off `dev`
- Bug fixes go on `fix/description` branches off `dev`

## Coding Standards

- Use C# conventions (PascalCase for public members, camelCase with underscore prefix for private fields)
- No external NuGet dependencies in the main project without explicit approval
- All new functionality should include unit tests
- Keep methods focused and small

## Pull Request Expectations

- One logical change per PR
- Include tests for new functionality
- Update documentation if user-visible behavior changes
- Ensure `dotnet build` and `dotnet test` pass with zero warnings

## Security

If you discover a security vulnerability, please report it privately rather than opening a public issue.  See [SECURITY.md](SECURITY.md) for details.
