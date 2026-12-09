# Build, Release and Publish Runbook

How the .NET Stellar SDK is built, released and published. All build, release and publish code lives in this
repository. Nothing runs from a maintainer's machine.

## Where things are

| What                        | Where                                                                           |
| --------------------------- | ------------------------------------------------------------------------------- |
| Package                     | [`stellar-dotnet-sdk` on NuGet](https://www.nuget.org/packages/stellar-dotnet-sdk) |
| API documentation site      | `gh-pages` branch, built with DocFX from `docs/docfx.json`                        |
| .NET SDK version            | `global.json`                                                                   |
| Package version (local)     | `<Version>` in `StellarDotnetSdk/StellarDotnetSdk.csproj`                       |
| Changelog                   | `CHANGELOG.md`                                                                  |
| XDR schemas and generator   | `StellarDotnetSdk.Xdr/schemes/`, `StellarDotnetSdk.Xdr/xdr-generator/`          |

## Workflows

| Workflow                   | Trigger                         | Does                                                                 |
| -------------------------- | ------------------------------- | -------------------------------------------------------------------- |
| `pack_and_test.yml`        | Pull request, push to `main`    | Builds all target frameworks, packs, runs unit tests                 |
| `xdr_generator_tests.yml`  | Pull request, push to `main`    | Tests the XDR generator                                              |
| `integration_tests.yml`    | Push to `main`, manual          | Runs integration tests against a Stellar network                     |
| `release_mgmt.yml`         | Push to `main`                  | Updates the draft GitHub release (release-drafter, PR labels)        |
| `publish_nuget.yml`        | GitHub release published        | Packs with the tag as version, validates, pushes to NuGet            |
| `update-documentation.yml` | GitHub release published, manual | Builds DocFX and pushes the site to `gh-pages`                      |

`appveyor.yml` is legacy and is not part of the release path.

## Build and test locally

```bash
dotnet restore stellar-dotnet-sdk.sln
dotnet build stellar-dotnet-sdk.sln --configuration Release
dotnet test StellarDotnetSdk.Tests/StellarDotnetSdk.Tests.csproj --configuration Release
dotnet pack stellar-dotnet-sdk.sln --configuration Release --output ./nuget
```

## Release

1. Merge the release's pull requests into `main`. Label each one (`breaking`, `feature`, `fix`, `documentation`,
   `chore`, `build`) so release-drafter sorts it and picks the next version.
2. Move the `[Unreleased]` entries in `CHANGELOG.md` under the new version and date. Set `<Version>` in
   `StellarDotnetSdk/StellarDotnetSdk.csproj` to the same version. Merge this into `main`.
3. Open the draft release on GitHub. Check the tag and the notes.
   - Regular release: tag without suffix, for example `17.0.1`. Leave "pre-release" off.
   - Pre-release: tag with a suffix, for example `18.0.0-beta`. Turn "pre-release" on.
   - `publish_nuget.yml` fails on purpose when the tag and the pre-release flag do not match.
4. Publish the release. This starts `publish_nuget.yml` and `update-documentation.yml`.
5. Check:
   - both workflow runs are green;
   - the new version is listed on NuGet (indexing can take some minutes);
   - the documentation site shows the new version.

## Protocol upgrades (XDR)

Follow `StellarDotnetSdk.Xdr/xdr-generator/README.md`. Copy the `.x` files from the stellar-xdr release tag of the
target protocol, not from `main`, then regenerate and release before the network upgrade.

## Recover from a failed publish

- `create_nuget` or `validate_nuget` failed: fix on `main`, delete the GitHub release and its tag, then publish a
  new release with the same tag.
- `deploy` failed (NuGet login or push): re-run the failed job from the Actions tab. The push uses
  `--skip-duplicate`, so a re-run is safe.
- A broken version is already on NuGet: NuGet versions cannot be replaced. Unlist the version on nuget.org and
  release a patch version.
- Documentation did not update: run `update-documentation.yml` by hand (workflow dispatch).

## Exceptions: what is not in the repository

| Item                            | Where it is                         | Why not in the repository                      |
| ------------------------------- | ----------------------------------- | ---------------------------------------------- |
| `NUGET_USER` (nuget.org account) | GitHub Actions secret               | Account identity for NuGet Trusted Publishing  |
| NuGet Trusted Publishing policy | nuget.org account settings          | Lives on nuget.org; trusts this repository's workflow, no long-lived API key |
| NuGet package owners            | nuget.org package settings          | Account access, managed on nuget.org           |

No long-lived NuGet API key exists: `NuGet/login` swaps a GitHub OIDC token for a short-lived key at publish time.
