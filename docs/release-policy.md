# Release and support policy

This page says how we number releases, when new Stellar protocols reach NuGet, which .NET versions we build for, and which versions still get fixes. It covers both packages, `stellar-dotnet-sdk` and `stellar-dotnet-sdk-xdr`, which always ship together with the same version number.

We don't release on a fixed schedule. Patches go out when fixes are ready, minors when a feature or a protocol is ready, and majors only when we have to (see below). Every release is listed in the [CHANGELOG](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/CHANGELOG.md).

## Versioning

We follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html). In practice:

- **Patch** (`17.0.x`): bug fixes and security fixes that don't need you to change your code or recompile. A fix that makes the SDK do what its docs already say is a patch, even when the old behavior was observable. The one exception to not changing your code is a property that turns out to be [optional on the network](#nullable-annotations).
- **Minor** (`17.x.0`): anything additive. New APIs, new SEP clients, new overloads of existing methods, new `[Obsolete]` markers, and support for a new Stellar protocol (see [Protocol support](#protocol-support)), including the new enum members and `ScAddress` subclasses a protocol brings.
- **Major** (`x.0.0`): a change that makes existing code fail to compile, fail at runtime without a recompile, or behave differently in a way you'd have to react to: removing or changing a public API (including adding a parameter to an existing method, even an optional one, since code compiled against the old signature then throws `MissingMethodException`), dropping a target framework, or a change to an existing XDR type that upstream forces on us. New compiler warnings from correcting a property that's [optional on the network](#nullable-annotations) don't count, even if you treat warnings as errors.

### Breaking changes we can't avoid: upstream XDR

`StellarDotnetSdk.Xdr` is generated from [stellar-xdr](https://github.com/stellar/stellar-xdr), and it has to match the wire format exactly. When upstream changes the type of something that already exists, we can't paper over it without diverging from what the network sends, so we take the break and release a major.

This is what happened with 17.0.0. stellar-xdr#312 widened contract event names, which turned `SCSpecEventV0.Name` from an `SCSymbol` into a `string`. Code that touched that property needed a source change, so Protocol 30 shipped as 17.0.0 instead of the 16.x minor we'd planned.

Additions from a protocol upgrade don't count. New enum members (for example `SC_ADDRESS_TYPE_MUXED_CONTRACT` or new `ContractCostType` values), new union arms and new `ScAddress` subclasses (for example `ScMuxedContractId`) ship in a minor. They do mean that a `switch` over those enums or subclasses can meet a case it hasn't seen, so the CHANGELOG calls them out under **Changed**, and a `default` branch in your code is a good idea. But new values are what a protocol upgrade is, and holding them back for a major would leave you unable to decode the network.

### Breaking changes we can avoid: the SDK layer

Everything outside the generated XDR is ours, so we keep it non-breaking within a major:

1. **Add** the new API in a minor, next to the old one.
2. **Mark** the old one `[Obsolete]` in the same minor, with a message that names the replacement.
3. **Remove** it in a later major, and only after at least one more minor has shipped with it marked `[Obsolete]`. If the next major comes right after the minor that marked it, the removal waits for the major after that.

Breaking changes that aren't forced on us (removing obsolete APIs, dropping a target framework) are tracked with the [`breaking`](https://github.com/Beans-BV/dotnet-stellar-sdk/labels/breaking) label and go out together in the next major, so you get one upgrade to plan for instead of several.

### Behavioral breaks

Some bug fixes change what the SDK does at runtime for code that compiles fine either way. When a fix could break callers who did nothing wrong, we ship it in a patch with a fallback to the old behavior for the cases the new behavior can't handle, and remove the fallback in the next major. If no safe fallback exists, the fix waits for a major.

The first case is the Horizon pagination fix ([#193](https://github.com/Beans-BV/dotnet-stellar-sdk/issues/193), [#273](https://github.com/Beans-BV/dotnet-stellar-sdk/pull/273)): following a page link now reuses your configured `HttpClient`, and falls back to the previous behavior where it can't, so it ships in a 17.0.x patch.

### Nullable annotations

Sometimes we annotate a property as non-nullable and it turns out the network can leave that field out. The annotation is the bug, so we correct it in a patch. This only covers reference types: going from `string` to `string?` doesn't change the compiled signature, so code you don't recompile keeps working. When you do recompile with nullable reference types on, you can get new warnings, and they fail your build if you treat warnings as errors. We list every property we change this way in the CHANGELOG under **Changed**.

Value types are different. Going from `DateTimeOffset` to `DateTimeOffset?` changes the signature, so it waits for a major. Until then, if the missing value makes the whole response fail, a patch can read it as the type's `default` instead. We only do that when `default` can't be mistaken for a real value: 0001-01-01 is clearly not a ledger time, but `false` or `0` could be real, so those wait for the major. You do have to check for `default` before using such a property, but the alternative is an exception and no response at all. If you use your own System.Text.Json source-generated context, the converter that does this can also give you a new build warning. We list these properties in the CHANGELOG under **Changed** too, with what to check for.

The first case is [#304](https://github.com/Beans-BV/dotnet-stellar-sdk/issues/304).

### What the recent releases looked like

16.0.0 (2026-10-03) and 17.0.0 (2026-10-29) came 26 days apart. 16.0.0 bundled Protocol 27 and 28 support with a lot of other breaking work, which is why those protocols reached NuGet weeks after they were ready. That's the pattern this policy is meant to stop. 17.0.0 was a major only because of the upstream `SCSpecEventV0.Name` change above. The next releases are 17.0.x patches.

## Protocol support

Support for a new Stellar protocol ships to NuGet **before the Mainnet vote**, in a **minor release of the current major**. The exception is an upstream XDR change to an existing type, which forces a major (see above). If the XDR is ready but the protocol isn't final yet, we may publish a pre-release built from it first.

The SDK only decodes what its XDR knows about, and every ledger after an upgrade can use new arms, so don't wait for the Mainnet date: upgrade the SDK before your network does. Testnet usually upgrades first.

To keep new XDR from surprising us, a scheduled workflow (`.github/workflows/xdr_drift_check.yml`) checks stellar-xdr's releases and opens an issue when upstream is past the version in [`StellarDotnetSdk.Xdr/schemes/STELLAR_XDR_VERSION`](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/StellarDotnetSdk.Xdr/schemes/STELLAR_XDR_VERSION).

## Target frameworks

We ship three target frameworks today:

| Target framework | Why it's there |
|------------------|----------------|
| `net10.0` | The current .NET LTS. Gets the newest crypto backend (NSec 26.x) and the full API. .NET 11 and later apps use this assembly too. |
| `net8.0` | The previous .NET LTS. .NET 8 reached end of support on 2026-11-10, so this one is on its way out (see [the plan for `net8.0`](#the-plan-for-net80)). |
| `netstandard2.1` | Unity (Unity 6 and 2022.3), Tizen and other runtimes that can't load a `net8.0`+ assembly. Microsoft's guidance doesn't call for it anymore, and we know that: we keep it on purpose for Unity, so please don't "clean it up". On Unity 2022.3, code that initializes SDK types with C# `required` members doesn't compile with the bundled compiler (see the [README](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/README.md#tfm-specific-api-notes)). |

NuGet picks the nearest match for your app. The [README](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/README.md#platform-support) lists the small API differences between the assemblies.

We build for LTS releases only. A Standard Term Support release like .NET 11 (GA in November 2026) runs our `net10.0` assembly, but we don't add a `net11.0` target. CI builds and tests on the .NET 10 SDK only, so we don't run the tests on the .NET 11 runtime today. The next target we expect to add is `net12.0`, the next LTS. Adding a target framework ships in a minor.

### When a .NET version reaches end of support

Dropping a target framework is a breaking change, so it waits for a major:

1. When a .NET version reaches [end of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core), we keep its target but stop fixing bugs that only happen on it. We say so in the CHANGELOG.
2. We drop the target in the **first major released after** that date. We don't cut a major just to drop a target framework.
3. Apps on that .NET version don't stop working: NuGet falls back to the `netstandard2.1` assembly. That assembly has a smaller API (see the README), which is why the change counts as breaking.

`netstandard2.1` follows Unity instead of Microsoft: we keep it as long as a Unity LTS we'd reasonably expect people to use can't consume a `net8.0`+ assembly.

### The plan for `net8.0`

> **Decided 2026-12-09:** `net8.0` is removed in 18.0.0.

Our Q4 2026 SCF proposal said we'd keep `net8.0` through 16.x and drop it in 17.0. We didn't: 17.0.0 shipped on 2026-10-29 with `net8.0` still in it. It went out fast to get Protocol 30 onto NuGet, and .NET 8 was still supported on that date, so dropping it then would have cut off a supported runtime.

So we **drop `net8.0` in 18.0.0**, following the rule above:

- 18.0.0 is already planned (cancellation token support, [#262](https://github.com/Beans-BV/dotnet-stellar-sdk/issues/262), is slated for it), so dropping `net8.0` there doesn't add an upgrade.
- Until then, 17.x keeps shipping `net8.0`, and fixes that only matter on .NET 8 aren't a priority.
- .NET 8 and .NET 9 apps will get the `netstandard2.1` assembly from 18.0.0 on. The main differences are SEP-9 date fields (`string?` instead of `DateOnly?`) and synchronous `HttpClient.Send`, which throws instead of retrying. Moving the app to .NET 10 avoids both.
- CI currently runs the `netstandard2.1` tests on a `net8.0` host, so those move to another host in the same change.

## Which versions get fixes

Only the latest release line gets fixes: bug fixes and security fixes ship as patches on the latest minor of the current major (17.x today). If 17.1.0 is out, a fix ships as 17.1.1, not 17.0.x.

We don't backport fixes to older majors. We're a small team, and keeping one line healthy is what we can promise right now. If that changes, this section is where we'll say so. Until then, the way to get a fix is to upgrade, which is one more reason we keep majors rare and list every break in the CHANGELOG.

Please report vulnerabilities privately as described in [SECURITY.md](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/SECURITY.md), not as public issues. We fix them on the current line and publish a GitHub security advisory when the fix is on NuGet.
