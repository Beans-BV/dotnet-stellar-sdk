# XDR Code Generator

Generates C# classes from [XDR](https://datatracker.ietf.org/doc/html/rfc4506) schema files (`.x`). Built on the [stellar/xdrgen](https://github.com/stellar/xdrgen) Ruby gem for parsing, with a custom C# generator.

## Prerequisites

- Ruby 3.4+
- Bundler (`gem install bundler`)

## Regenerating XDR classes

From the repo root:

```bash
# Linux / macOS
./StellarDotnetSdk.Xdr/xdr-generator/generate.sh

# Windows
StellarDotnetSdk.Xdr\xdr-generator\generate.bat
```

Or manually:

```bash
cd StellarDotnetSdk.Xdr/xdr-generator
bundle install
bundle exec ruby generate.rb
```

This reads `StellarDotnetSdk.Xdr/schemes/*.x` and writes `.cs` files into `StellarDotnetSdk.Xdr/`.

## Updating XDR schemas

Pick the [stellar/stellar-xdr](https://github.com/stellar/stellar-xdr) release tag (e.g. `v30.0`) that matches the protocol the network runs; `main` usually carries staging work for the next protocol. Then copy the `.x` files from upstream's `curr` branch, at the commit generated from that tag, into `StellarDotnetSdk.Xdr/schemes/`, and regenerate.

Copy from `curr`, not from the tag itself. The tag still has its feature-gated blocks (see below), which xdrgen cannot parse. Upstream's `generate.yml` rebuilds `curr` from `main` with all feature gates off when `main` is pushed, and names the `main` commit in the message (`Generate from main (4f524bb)`), so the commit for a tag is the one that names the tag's commit. Not every `main` commit gets one; if the `git log` below prints nothing, see [Feature-gated blocks](#feature-gated-blocks).

```bash
git clone https://github.com/stellar/stellar-xdr.git && cd stellar-xdr
tag=v30.0
git log origin/curr --format='%H %s' --grep="Generate from main ($(git rev-parse --short=7 "$tag^{commit}"))"
# 579a90b2654e3811e8b672e128a5e094c7325b27 Generate from main (4f524bb)
git checkout --detach 579a90b2654e3811e8b672e128a5e094c7325b27
cp *.x <sdk>/StellarDotnetSdk.Xdr/schemes/
```

Then write the tag into `StellarDotnetSdk.Xdr/schemes/STELLAR_XDR_VERSION` and check that the schemas match it:

```bash
cd <sdk>/StellarDotnetSdk.Xdr/xdr-generator
ruby check_schemes_pin.rb
```

`check_schemes_pin.rb` clones the tag, strips its feature-gated blocks itself and compares the result with `schemes/*.x`, file by file. The XDR Generator Tests workflow runs it on every pull request, so the schemas and the version file cannot drift apart. The scheduled `xdr_drift_check.yml` workflow compares the version file with the newest stellar-xdr release every Monday and opens an issue when upstream has moved on.

### Feature-gated blocks

Upstream wraps unreleased or test-only definitions in C preprocessor blocks such as `#ifdef CAP_0084_MUXED_CONTRACT` or `#ifdef TEST_FEATURE`. xdrgen has no preprocessor and fails with an unhelpful parse error on a directive, and simply un-wrapping a gated block would ship types that are not part of the protocol. `curr` already has every gated block removed: the block's `#ifdef`/`#endif` lines and everything between them, including the leading `,` that a gated enum member carries inside its block.

If a tag has no generated `curr` commit, check out the tag itself in the stellar-xdr clone (`git checkout --detach v30.0`) and strip its files with the stripper `check_schemes_pin.rb` uses:

```bash
cd <sdk>/StellarDotnetSdk.Xdr/xdr-generator
ruby -r./generator/feature_gates -e 'ARGV.each { |f| File.binwrite(File.join("../schemes", File.basename(f)), FeatureGates.strip(File.binread(f), f)) }' <stellar-xdr>/*.x
```

The stripper only understands `#ifdef`, `#ifndef`, `#else` and `#endif` (upstream has only used `#ifdef` and `#endif` so far) and fails on any other directive rather than guess.

`generate.rb` refuses to run, and the snapshot suite fails (`test_schemes_have_no_preprocessor_directives`), if any `schemes/*.x` still contains a preprocessor directive.

For v30.0 the only gated block is the `TEST_FEATURE` block in `Stellar-types.x` (`struct TestNextType`). (v28.0 also gated CAP-84 behind `CAP_0084_MUXED_CONTRACT`; v30.0 ungates it.)

### String typedefs keep their raw bytes

XDR strings are byte strings with no encoding guarantee. A generated string typedef (e.g. `SCString`, `SCSymbol`, `String32`) stores the wire bytes in `InnerBytes` and encodes and decodes them verbatim; `InnerValue` is a UTF-8 view of those bytes. Use `InnerBytes` whenever the exact bytes matter, for example CAP-85 executable tags, which form part of a ledger key. Like a bounded opaque or array, a string typedef enforces its declared maximum length in bytes (`<N>`): encoding a longer value throws `ArgumentException`, and decoding a longer length prefix throws `InvalidDataException`. Strings declared inline in a struct or union (e.g. `string text<28>`) are still generated as plain `string` properties, without the length check.

## Running tests

Snapshot tests verify the generator output against expected files:

```bash
cd StellarDotnetSdk.Xdr/xdr-generator
bundle install
bundle exec ruby -Itest test/generator_snapshot_test.rb
```

After intentional generator changes, update the snapshots:

```bash
UPDATE_SNAPSHOTS=1 bundle exec ruby -Itest test/generator_snapshot_test.rb
```

## Directory layout

```
xdr-generator/
  generate.sh / generate.bat    # Shell wrappers
  generate.rb                   # Entry point
  check_schemes_pin.rb          # Checks schemes/*.x against STELLAR_XDR_VERSION
  Gemfile                       # Ruby dependencies (xdrgen gem)
  generator/
    generator.rb                # C# code generator
    preprocessor_check.rb       # Rejects #ifdef blocks left in schemes/*.x
    feature_gates.rb            # Strips upstream #ifdef blocks (used by check_schemes_pin.rb)
    templates/
      XdrDataInputStream.erb    # Binary input stream template
      XdrDataOutputStream.erb   # Binary output stream template
  test/
    generator_snapshot_test.rb  # Minitest snapshot tests
    fixtures/xdrgen/*.x         # XDR test fixtures
    snapshots/*/                # Expected output per fixture
```
