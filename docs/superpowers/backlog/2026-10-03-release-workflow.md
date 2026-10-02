# Release workflow: to settle before publishing 10.1.0

The 10.1.0 packages stay local until they are tested in the Kamersoft application (owner, 2026-10-03). `Release.yml` is
left as it is until then; it cannot publish a correct 10.1.0 in its current form.

1. Version. `git describe --tags --abbrev=0` returns the nearest tag of any name: the `archive/10.0.16` and
   `archive/10.1.0-wip` tags make the computed version invalid (the SemVer check fails). Matching `v*` only, it would
   start from `v10.0.2` and, with no `feat:` commit, compute 10.0.3, then rewrite every `<Version>` and
   `<PackageVersion>` to it (not `<AssemblyVersion>`/`<FileVersion>`, which would stay 10.1.0.0). Decide: a
   `workflow_dispatch` release that reads the version from the csproj files, or a fixed commit-based scheme.
2. Triggers. A push to `main` or to any `release/*` branch runs the release; the default branch is `master`.
3. CHANGELOG. The "Update CHANGELOG.md from README" step prepends the whole root README to CHANGELOG.md on every release.
4. Tests. The workflow builds and packs without running the tests; CI.yml runs them (and the AOT gate) separately.
5. Actions. `actions/create-release@v1` and `actions/upload-release-asset@v1` are archived, and the asset path is the
   `./artifacts` directory, which the upload action does not accept (it needs a file).
6. Packages. `dotnet pack` packs the whole solution into `./artifacts`; `dotnet nuget push "./artifacts/*.nupkg"`
   pushes the .snupkg next to each package. The Generators package no longer produces a legacy `.symbols.nupkg`
   (IncludeSource removed in the release pass).
7. Downstream dispatch. The `repository_dispatch` step calls `github.repos.createDispatchEvent`, the pre-v5
   github-script API; on `actions/github-script@v7` it is `github.rest.repos.createDispatchEvent`.

Removed in the release pass: `Preview.yml` (the same version computation, and `github.issues.createComment`, which
fails on github-script v7) and `dotnet.yml` (a Debug build of master with the tests commented out, covered by CI.yml).
