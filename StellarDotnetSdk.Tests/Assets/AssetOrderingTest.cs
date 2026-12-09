using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.Assets;
using StellarDotnetSdk.LedgerEntries;
using StellarDotnetSdk.LiquidityPool;
using XDR = StellarDotnetSdk.Xdr;

namespace StellarDotnetSdk.Tests.Assets;

/// <summary>
///     Pins <see cref="Asset.CompareTo" /> to the order stellar-core uses, which compares the XDR assets field by
///     field (type, zero-padded code bytes, then the issuer's raw 32-byte key). For these fixed-size encodings that is
///     the same as comparing the serialized XDR bytes.
/// </summary>
[TestClass]
public class AssetOrderingTest
{
    // From issue #257: A is lower by key bytes but higher as strkey text, because the issuers first differ at
    // 'V' vs '5' and base32 puts the digits 2-7 after 'Z'.
    private const string LowerIssuer = "GBVGV5HAF2I34PET27RK5KKBMTK2SH2O365ACCDMBSS45KWPGW2UB6C5";
    private const string HigherIssuer = "GB5Z5P4R6AA7HM3BXWFTNPJILIF5LCMV7KABR2GWXRSBSYY2QMQL3K7W";

    /// <summary>
    ///     Verifies that credit assets with the same code order by the issuer's key bytes, not its strkey text.
    /// </summary>
    [TestMethod]
    public void CompareTo_SameCodeIssuersDifferingAtLetterVsDigit_OrdersByKeyBytes()
    {
        // Arrange
        Assert.IsTrue(string.CompareOrdinal(LowerIssuer, HigherIssuer) > 0, "precondition: text order is reversed");
        var lower4 = new AssetTypeCreditAlphaNum4("USD", LowerIssuer);
        var higher4 = new AssetTypeCreditAlphaNum4("USD", HigherIssuer);
        var lower12 = new AssetTypeCreditAlphaNum12("USDCOIN", LowerIssuer);
        var higher12 = new AssetTypeCreditAlphaNum12("USDCOIN", HigherIssuer);

        // Act & Assert
        Assert.IsTrue(lower4.CompareTo(higher4) < 0);
        Assert.IsTrue(higher4.CompareTo(lower4) > 0);
        Assert.IsTrue(lower12.CompareTo(higher12) < 0);
        Assert.IsTrue(higher12.CompareTo(lower12) > 0);
    }

    /// <summary>
    ///     Verifies that liquidity pool parameters accept the issue #257 pair in key-byte order and reject the reverse.
    /// </summary>
    [TestMethod]
    public void LiquidityPoolConstantProductParameters_IssuePair_AcceptsKeyByteOrderAndRejectsReverse()
    {
        AssertPoolOrder(new AssetTypeCreditAlphaNum4("USD", LowerIssuer),
            new AssetTypeCreditAlphaNum4("USD", HigherIssuer));
    }

    /// <summary>
    ///     Verifies the pool order for more issuer pairs whose strkey text order disagrees with their key-byte order,
    ///     generated the same way as the pair in issue #257.
    /// </summary>
    [TestMethod]
    public void LiquidityPoolConstantProductParameters_GeneratedMisorderedPairs_AcceptsKeyByteOrderAndRejectsReverse()
    {
        // Arrange
        var random = new Random(257);
        var pairs = new List<(string Lower, string Higher)>();
        while (pairs.Count < 10)
        {
            var a = RandomIssuer(random);
            var b = RandomIssuer(random);
            var byteOrder = Math.Sign(CompareBytes(StrKey.DecodeEd25519PublicKey(a), StrKey.DecodeEd25519PublicKey(b)));
            if (byteOrder != 0 && byteOrder != Math.Sign(string.CompareOrdinal(a, b)))
            {
                pairs.Add(byteOrder < 0 ? (a, b) : (b, a));
            }
        }

        // Act & Assert
        foreach (var (lower, higher) in pairs)
        {
            AssertPoolOrder(new AssetTypeCreditAlphaNum4("USD", lower), new AssetTypeCreditAlphaNum4("USD", higher));
            AssertPoolOrder(new AssetTypeCreditAlphaNum12("USDCOIN", lower),
                new AssetTypeCreditAlphaNum12("USDCOIN", higher));
        }
    }

    /// <summary>
    ///     Verifies that decoding the XDR of the issue #257 pool accepts the key-byte order and rejects the reverse,
    ///     both for a <c>ChangeTrust</c> pool share asset and for a liquidity pool ledger entry.
    /// </summary>
    [TestMethod]
    public void FromXdr_IssuePairPool_DecodesKeyByteOrderAndRejectsReverse()
    {
        // Arrange
        var lower = new AssetTypeCreditAlphaNum4("USD", LowerIssuer);
        var higher = new AssetTypeCreditAlphaNum4("USD", HigherIssuer);

        // Act
        var changeTrustAsset =
            (LiquidityPoolShareChangeTrustAsset)ChangeTrustAsset.FromXdr(PoolShareXdr(lower, higher));
        var poolEntry = LiquidityPoolConstantProduct.FromXdr(PoolEntryXdr(lower, higher));

        // Assert
        var changeTrustParameters = (LiquidityPoolConstantProductParameters)changeTrustAsset.Parameters;
        Assert.AreEqual(lower, changeTrustParameters.AssetA);
        Assert.AreEqual(higher, changeTrustParameters.AssetB);
        Assert.AreEqual(lower, poolEntry.Parameters.AssetA);
        Assert.AreEqual(higher, poolEntry.Parameters.AssetB);

        Assert.ThrowsException<ArgumentException>(() => ChangeTrustAsset.FromXdr(PoolShareXdr(higher, lower)));
        Assert.ThrowsException<ArgumentException>(() =>
            LiquidityPoolConstantProduct.FromXdr(PoolEntryXdr(higher, lower)));
    }

    /// <summary>
    ///     Verifies the documented contract for invalid issuers: comparing two credit assets with the same code and
    ///     different issuers throws <see cref="ArgumentException" /> when either issuer is not a valid account ID,
    ///     while an asset with an invalid issuer still compares equal to an identical asset.
    /// </summary>
    [TestMethod]
    public void CompareTo_SameCodeWithInvalidIssuer_ThrowsArgumentException()
    {
        // Arrange
        string[] invalidIssuers =
        [
            "",
            "GABC",
            "not-an-account-id",
            HigherIssuer[..^1] + (HigherIssuer[^1] == 'A' ? 'B' : 'A'), // bad checksum
            StrKey.EncodeContractId(new byte[32]), // valid strkey, wrong version byte
        ];

        foreach (var invalidIssuer in invalidIssuers)
        {
            var valid4 = new AssetTypeCreditAlphaNum4("USD", LowerIssuer);
            var invalid4 = new AssetTypeCreditAlphaNum4("USD", invalidIssuer);
            var valid12 = new AssetTypeCreditAlphaNum12("USDCOIN", LowerIssuer);
            var invalid12 = new AssetTypeCreditAlphaNum12("USDCOIN", invalidIssuer);

            // Act & Assert
            Assert.ThrowsException<ArgumentException>(() => valid4.CompareTo(invalid4), $"'{invalidIssuer}'");
            Assert.ThrowsException<ArgumentException>(() => invalid4.CompareTo(valid4), $"'{invalidIssuer}'");
            Assert.ThrowsException<ArgumentException>(() => valid12.CompareTo(invalid12), $"'{invalidIssuer}'");
            Assert.ThrowsException<ArgumentException>(() => invalid12.CompareTo(valid12), $"'{invalidIssuer}'");
            Assert.AreEqual(0, invalid4.CompareTo(new AssetTypeCreditAlphaNum4("USD", invalidIssuer)));
        }
    }

    /// <summary>
    ///     Verifies that <see cref="Asset.CompareTo" /> stays consistent with <see cref="Asset.Equals(object)" /> when
    ///     two issuer strings decode to the same key (the strkey decoder accepts lowercase), so a sorted collection does
    ///     not merge assets that <c>Equals</c> keeps apart.
    /// </summary>
    [TestMethod]
    public void CompareTo_IssuerSpellingsOfSameKey_NonZeroLikeEquals()
    {
        // Arrange
        var lowercaseIssuer = LowerIssuer.ToLowerInvariant();
        CollectionAssert.AreEqual(StrKey.DecodeEd25519PublicKey(LowerIssuer),
            StrKey.DecodeEd25519PublicKey(lowercaseIssuer), "precondition: both spellings decode to the same key");
        Asset[] pairs =
        [
            new AssetTypeCreditAlphaNum4("USD", LowerIssuer), new AssetTypeCreditAlphaNum4("USD", lowercaseIssuer),
            new AssetTypeCreditAlphaNum12("USDCOIN", LowerIssuer),
            new AssetTypeCreditAlphaNum12("USDCOIN", lowercaseIssuer),
        ];

        for (var i = 0; i < pairs.Length; i += 2)
        {
            var upper = pairs[i];
            var lower = pairs[i + 1];

            // Act & Assert
            Assert.IsFalse(upper.Equals(lower));
            Assert.AreNotEqual(0, upper.CompareTo(lower));
            Assert.AreEqual(-Math.Sign(upper.CompareTo(lower)), Math.Sign(lower.CompareTo(upper)));
            Assert.AreEqual(2, new SortedSet<Asset>(new[] { upper, lower }, Comparer<Asset>.Create((x, y) => x.CompareTo(y))).Count);
        }
    }

    /// <summary>
    ///     Verifies that a secret seed passed as an issuer by mistake does not end up in the exception text, which is
    ///     often logged, whether the comparison is called directly or through the liquidity pool types.
    /// </summary>
    [TestMethod]
    public void CompareTo_SameCodeWithSecretSeedAsIssuer_ExceptionDoesNotContainSeed()
    {
        // Arrange
        var seed = KeyPair.Random().SecretSeed!;
        var valid = new AssetTypeCreditAlphaNum4("USD", LowerIssuer);
        var mistaken = new AssetTypeCreditAlphaNum4("USD", seed);

        // Act
        Exception[] exceptions =
        [
            Assert.ThrowsException<ArgumentException>(() => valid.CompareTo(mistaken)),
            Assert.ThrowsException<ArgumentException>(() => mistaken.CompareTo(valid)),
            Assert.ThrowsException<ArgumentException>(() =>
                new LiquidityPoolConstantProductParameters(valid, mistaken, LiquidityPoolParameters.Fee)),
            Assert.ThrowsException<ArgumentException>(() =>
                new LiquidityPoolId(XDR.LiquidityPoolType.LiquidityPoolTypeEnum.LIQUIDITY_POOL_CONSTANT_PRODUCT, valid,
                    mistaken, LiquidityPoolParameters.Fee)),
        ];

        // Assert
        foreach (var e in exceptions)
        {
            Assert.IsFalse(e.ToString().Contains(seed), e.ToString());
        }
    }

    /// <summary>
    ///     Verifies that asset codes order like stellar-core's zero-padded code arrays: a code sorts before every
    ///     longer code it is a prefix of, and digits sort before letters.
    /// </summary>
    [TestMethod]
    public void CompareTo_CodesSharingAPrefix_OrdersLikeZeroPaddedBytes()
    {
        // Arrange
        string[] codes4 = ["A", "A1", "AB", "ABC", "ABCD", "AZ", "B", "Z", "a", "z"];
        string[] codes12 = ["ABCDE", "ABCDE1", "ABCDEF", "ABCDEFGHIJKL", "ABCDZ", "abcde"];

        // Act & Assert
        foreach (var x in codes4)
        {
            foreach (var y in codes4)
            {
                AssertAgreesWithXdr(new AssetTypeCreditAlphaNum4(x, LowerIssuer),
                    new AssetTypeCreditAlphaNum4(y, HigherIssuer));
            }
        }

        foreach (var x in codes12)
        {
            foreach (var y in codes12)
            {
                AssertAgreesWithXdr(new AssetTypeCreditAlphaNum12(x, LowerIssuer),
                    new AssetTypeCreditAlphaNum12(y, HigherIssuer));
            }
        }
    }

    /// <summary>
    ///     Verifies that <see cref="AssetTypeCreditAlphaNum4.CompareTo" /> agrees with a raw-byte comparison of the XDR
    ///     assets over random pairs.
    /// </summary>
    [TestMethod]
    public void CompareTo_RandomCreditAlphaNum4Pairs_AgreesWithXdrByteOrder()
    {
        var random = new Random(4);
        var issuers = Enumerable.Range(0, 32).Select(_ => RandomIssuer(random)).ToArray();
        for (var i = 0; i < 5000; i++)
        {
            AssertAgreesWithXdr(RandomCreditAlphaNum4(random, issuers), RandomCreditAlphaNum4(random, issuers));
        }
    }

    /// <summary>
    ///     Verifies that <see cref="AssetTypeCreditAlphaNum12.CompareTo" /> agrees with a raw-byte comparison of the
    ///     XDR assets over random pairs.
    /// </summary>
    [TestMethod]
    public void CompareTo_RandomCreditAlphaNum12Pairs_AgreesWithXdrByteOrder()
    {
        var random = new Random(12);
        var issuers = Enumerable.Range(0, 32).Select(_ => RandomIssuer(random)).ToArray();
        for (var i = 0; i < 5000; i++)
        {
            AssertAgreesWithXdr(RandomCreditAlphaNum12(random, issuers), RandomCreditAlphaNum12(random, issuers));
        }
    }

    /// <summary>
    ///     Verifies that <see cref="Asset.CompareTo" /> agrees with a raw-byte comparison of the XDR assets over random
    ///     pairs that mix native, alphanum4 and alphanum12 assets.
    /// </summary>
    [TestMethod]
    public void CompareTo_RandomMixedPairs_AgreesWithXdrByteOrder()
    {
        var random = new Random(30);
        var issuers = Enumerable.Range(0, 32).Select(_ => RandomIssuer(random)).ToArray();
        for (var i = 0; i < 5000; i++)
        {
            AssertAgreesWithXdr(RandomAsset(random, issuers), RandomAsset(random, issuers));
        }
    }

    private static void AssertPoolOrder(Asset lower, Asset higher)
    {
        var parameters = new LiquidityPoolConstantProductParameters(lower, higher, LiquidityPoolParameters.Fee);
        Assert.AreEqual(lower, parameters.AssetA);
        Assert.AreEqual(higher, parameters.AssetB);
        _ = new LiquidityPoolId(XDR.LiquidityPoolType.LiquidityPoolTypeEnum.LIQUIDITY_POOL_CONSTANT_PRODUCT, lower,
            higher, LiquidityPoolParameters.Fee);

        var reversed = Assert.ThrowsException<ArgumentException>(() =>
            new LiquidityPoolConstantProductParameters(higher, lower, LiquidityPoolParameters.Fee));
        Assert.AreEqual("Asset A must be < Asset B, in the order defined by Asset.CompareTo.", reversed.Message);
        Assert.ThrowsException<ArgumentException>(() =>
            new LiquidityPoolId(XDR.LiquidityPoolType.LiquidityPoolTypeEnum.LIQUIDITY_POOL_CONSTANT_PRODUCT, higher,
                lower, LiquidityPoolParameters.Fee));
    }

    private static XDR.LiquidityPoolConstantProductParameters PoolParametersXdr(Asset assetA, Asset assetB)
    {
        // Built by hand: the SDK's own parameters type refuses to construct the reversed order.
        return new XDR.LiquidityPoolConstantProductParameters
        {
            AssetA = assetA.ToXdr(),
            AssetB = assetB.ToXdr(),
            Fee = new XDR.Int32(LiquidityPoolParameters.Fee),
        };
    }

    private static XDR.ChangeTrustAsset PoolShareXdr(Asset assetA, Asset assetB)
    {
        return new XDR.ChangeTrustAsset
        {
            Discriminant = XDR.AssetType.Create(XDR.AssetType.AssetTypeEnum.ASSET_TYPE_POOL_SHARE),
            LiquidityPool = new XDR.LiquidityPoolParameters
            {
                Discriminant = XDR.LiquidityPoolType.Create(
                    XDR.LiquidityPoolType.LiquidityPoolTypeEnum.LIQUIDITY_POOL_CONSTANT_PRODUCT),
                ConstantProduct = PoolParametersXdr(assetA, assetB),
            },
        };
    }

    private static XDR.LiquidityPoolEntry.LiquidityPoolEntryBody.LiquidityPoolEntryConstantProduct PoolEntryXdr(
        Asset assetA, Asset assetB)
    {
        return new XDR.LiquidityPoolEntry.LiquidityPoolEntryBody.LiquidityPoolEntryConstantProduct
        {
            Params = PoolParametersXdr(assetA, assetB),
            ReserveA = new XDR.Int64(1000),
            ReserveB = new XDR.Int64(2000),
            TotalPoolShares = new XDR.Int64(1000000),
            PoolSharesTrustLineCount = new XDR.Int64(10),
        };
    }

    private static void AssertAgreesWithXdr(Asset x, Asset y)
    {
        var expected = Math.Sign(CompareBytes(EncodeXdr(x), EncodeXdr(y)));
        Assert.AreEqual(expected, Math.Sign(x.CompareTo(y)),
            $"{x.CanonicalName()} vs {y.CanonicalName()}");
        Assert.AreEqual(-expected, Math.Sign(y.CompareTo(x)),
            $"{y.CanonicalName()} vs {x.CanonicalName()}");
    }

    private static byte[] EncodeXdr(Asset asset)
    {
        var stream = new XDR.XdrDataOutputStream();
        XDR.Asset.Encode(stream, asset.ToXdr());
        return stream.ToArray();
    }

    private static int CompareBytes(byte[] x, byte[] y)
    {
        return x.AsSpan().SequenceCompareTo(y);
    }

    private static string RandomIssuer(Random random)
    {
        var key = new byte[32];
        random.NextBytes(key);
        return KeyPair.FromPublicKey(key).AccountId;
    }

    private static string RandomCode(Random random, int minLength, int maxLength)
    {
        // A small alphabet with digits, upper and lower case, so that equal codes and shared prefixes are common.
        const string alphabet = "019AZaz";
        var length = random.Next(minLength, maxLength + 1);
        return new string(Enumerable.Range(0, length).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
    }

    private static AssetTypeCreditAlphaNum4 RandomCreditAlphaNum4(Random random, string[] issuers)
    {
        return new AssetTypeCreditAlphaNum4(RandomCode(random, 1, 2), issuers[random.Next(issuers.Length)]);
    }

    private static AssetTypeCreditAlphaNum12 RandomCreditAlphaNum12(Random random, string[] issuers)
    {
        return new AssetTypeCreditAlphaNum12("ASSE" + RandomCode(random, 1, 2), issuers[random.Next(issuers.Length)]);
    }

    private static Asset RandomAsset(Random random, string[] issuers)
    {
        return random.Next(3) switch
        {
            0 => new AssetTypeNative(),
            1 => RandomCreditAlphaNum4(random, issuers),
            _ => RandomCreditAlphaNum12(random, issuers),
        };
    }
}