The .NET Stellar SDK facilitates client integration with the Stellar Horizon API server and submission of Stellar
transactions. It has two main uses: querying Horizon and building, signing, and submitting transactions to the Stellar
network.

## Supported target frameworks

| TFM | Platforms |
|-----|-----------|
| `net10.0` | .NET 10 |
| `net8.0` | .NET 8 (deprecated, removed in 18.0.0) |
| `netstandard2.1` | Unity, Tizen, portable libraries |

On `netstandard2.1`, SEP-0009 date properties are `string?` (ISO `yyyy-MM-dd`); on `net8.0` / `net10.0` they are `DateOnly?`.

.NET 8 reached end of support on 2026-11-10. From 18.0.0 on, .NET 8 and .NET 9 apps resolve the `netstandard2.1` assembly; move to .NET 10 to keep the `net10.0` one. See the [release and support policy](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/docs/release-policy.md) for how we version releases, when new protocols reach NuGet, and which versions get fixes.

.NET MAUI: validated on an Android emulator and four physical Android devices; iOS is not validated yet. See [MAUI compatibility](https://github.com/Beans-BV/dotnet-stellar-sdk/blob/main/docs/maui-compatibility.md) for results, workarounds and known limitations.
