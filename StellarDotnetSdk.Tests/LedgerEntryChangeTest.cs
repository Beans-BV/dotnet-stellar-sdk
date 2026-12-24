using System;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StellarDotnetSdk.Accounts;
using StellarDotnetSdk.LedgerEntries;
using StellarDotnetSdk.LedgerKeys;
using StellarDotnetSdk.Xdr;
using XdrLedgerEntry = StellarDotnetSdk.Xdr.LedgerEntry;
using LedgerEntryChange = StellarDotnetSdk.Xdr.LedgerEntryChange;
using LedgerEntryChangeTypeEnum = StellarDotnetSdk.Xdr.LedgerEntryChangeType.LedgerEntryChangeTypeEnum;
using LedgerKey = StellarDotnetSdk.Xdr.LedgerKey;

namespace StellarDotnetSdk.Tests;

/// <summary>
///     Unit tests for <see cref="LedgerEntryChange" /> XDR type deserialization.
/// </summary>
[TestClass]
public class LedgerEntryChangeTest
{
    /// <summary>
    ///     Verifies that FromXdrBase64 correctly deserializes LEDGER_ENTRY_CREATED change.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryChangeCreated_ReturnsLedgerEntryCreated()
    {
        // Arrange
        var xdrLedgerEntryChange = new LedgerEntryChange
        {
            Discriminant =
                LedgerEntryChangeType.Create(LedgerEntryChangeTypeEnum.LEDGER_ENTRY_CREATED),
            Created = CreateDummyLedgerEntry(),
        };

        // Act
        var os = new XdrDataOutputStream();
        LedgerEntryChange.Encode(os, xdrLedgerEntryChange);
        var xdrBase64 = Convert.ToBase64String(os.ToArray());
        var decodedLedgerEntryChange = LedgerEntries.LedgerEntryChange.FromXdrBase64(xdrBase64);

        // Assert
        Assert.IsInstanceOfType(decodedLedgerEntryChange, typeof(LedgerEntryCreated));
        var createdLedger = (LedgerEntryCreated)decodedLedgerEntryChange;
        AssertEqualLedgerDataEntries(xdrLedgerEntryChange.Created.Data.Data,
            (LedgerEntryData)createdLedger.CreatedEntry);
    }

    /// <summary>
    ///     Verifies that FromXdrBase64 correctly deserializes LEDGER_ENTRY_RESTORED change.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryChangeRestored_ReturnsLedgerEntryRestored()
    {
        // Arrange
        var xdrLedgerEntryChange = new LedgerEntryChange
        {
            Discriminant =
                LedgerEntryChangeType.Create(LedgerEntryChangeTypeEnum.LEDGER_ENTRY_RESTORED),
            Restored = CreateDummyLedgerEntry(),
        };

        // Act
        var os = new XdrDataOutputStream();
        LedgerEntryChange.Encode(os, xdrLedgerEntryChange);
        var xdrBase64 = Convert.ToBase64String(os.ToArray());
        var decodedLedgerEntryChange = LedgerEntries.LedgerEntryChange.FromXdrBase64(xdrBase64);

        // Assert
        Assert.IsInstanceOfType(decodedLedgerEntryChange, typeof(LedgerEntryRestored));
        var restoredLedger = (LedgerEntryRestored)decodedLedgerEntryChange;
        AssertEqualLedgerDataEntries(xdrLedgerEntryChange.Restored.Data.Data,
            (LedgerEntryData)restoredLedger.RestoredEntry);
    }

    /// <summary>
    ///     Verifies that FromXdrBase64 correctly deserializes LEDGER_ENTRY_UPDATED change.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryChangeUpdated_ReturnsLedgerEntryUpdated()
    {
        // Arrange
        var xdrLedgerEntryChange = new LedgerEntryChange
        {
            Discriminant =
                LedgerEntryChangeType.Create(LedgerEntryChangeTypeEnum.LEDGER_ENTRY_UPDATED),
            Updated = CreateDummyLedgerEntry(),
        };

        // Act
        var os = new XdrDataOutputStream();
        LedgerEntryChange.Encode(os, xdrLedgerEntryChange);
        var xdrBase64 = Convert.ToBase64String(os.ToArray());
        var decodedLedgerEntryChange = LedgerEntries.LedgerEntryChange.FromXdrBase64(xdrBase64);

        // Assert
        Assert.IsInstanceOfType(decodedLedgerEntryChange, typeof(LedgerEntryUpdated));
        var updatedLedger = (LedgerEntryUpdated)decodedLedgerEntryChange;
        AssertEqualLedgerDataEntries(xdrLedgerEntryChange.Updated.Data.Data,
            (LedgerEntryData)updatedLedger.UpdatedEntry);
    }

    /// <summary>
    ///     Verifies that FromXdrBase64 correctly deserializes LEDGER_ENTRY_STATE change.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryChangeState_ReturnsLedgerEntryState()
    {
        // Arrange
        var xdrLedgerEntryChange = new LedgerEntryChange
        {
            Discriminant =
                LedgerEntryChangeType.Create(LedgerEntryChangeTypeEnum.LEDGER_ENTRY_STATE),
            State = CreateDummyLedgerEntry(),
        };

        // Act
        var os = new XdrDataOutputStream();
        LedgerEntryChange.Encode(os, xdrLedgerEntryChange);
        var xdrBase64 = Convert.ToBase64String(os.ToArray());
        var decodedLedgerEntryChange = LedgerEntries.LedgerEntryChange.FromXdrBase64(xdrBase64);

        // Assert
        Assert.IsInstanceOfType(decodedLedgerEntryChange, typeof(LedgerEntryState));
        var stateLedger = (LedgerEntryState)decodedLedgerEntryChange;
        AssertEqualLedgerDataEntries(xdrLedgerEntryChange.State.Data.Data, (LedgerEntryData)stateLedger.State);
    }

    /// <summary>
    ///     Verifies that FromXdrBase64 correctly deserializes LEDGER_ENTRY_REMOVED change.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryChangeRemoved_ReturnsLedgerEntryRemoved()
    {
        // Arrange
        var xdrLedgerEntryChange = new LedgerEntryChange
        {
            Discriminant =
                LedgerEntryChangeType.Create(LedgerEntryChangeTypeEnum.LEDGER_ENTRY_REMOVED),
            Removed = new LedgerKey
            {
                Discriminant = LedgerEntryType.Create(LedgerEntryType.LedgerEntryTypeEnum.ACCOUNT),
                Account = new LedgerKey.LedgerKeyAccount
                {
                    AccountID = new AccountID(KeyPair.Random().XdrPublicKey),
                },
            },
        };

        // Act
        var os = new XdrDataOutputStream();
        LedgerEntryChange.Encode(os, xdrLedgerEntryChange);
        var xdrBase64 = Convert.ToBase64String(os.ToArray());
        var decodedLedgerEntryChange = LedgerEntries.LedgerEntryChange.FromXdrBase64(xdrBase64);

        // Assert
        Assert.IsInstanceOfType(decodedLedgerEntryChange, typeof(LedgerEntryRemoved));
        var removedLedger = (LedgerEntryRemoved)decodedLedgerEntryChange;
        var decodedKey = (LedgerKeyAccount)removedLedger.RemovedKey;
        CollectionAssert.AreEqual(xdrLedgerEntryChange.Removed.Account.AccountID.InnerValue.Ed25519.InnerValue,
            decodedKey.Account.PublicKey);
    }

    /// <summary>
    ///     Verifies that a LEDGER_ENTRY_STATE change whose v1 extension has no sponsor deserializes with a null
    ///     SponsoringId instead of throwing NullReferenceException. Input is the pre-image of a trustline entry taken
    ///     from pubnet transaction 65ce16557e8a5b119db24e3ec67a0a3b28ac5075e32086c03ae1d90219fb88b1.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryStateWithV1ExtensionWithoutSponsor_SponsoringIdIsNull()
    {
        // Arrange
        const string change =
            "AAAAAwPnO74AAAABAAAAALPujGdsVBJSBxWA0Rpe5htne/qrM14kksTD08BZ+offAAAAAlNUQVJEVVNUAAAAAAAAAACetoGrvOujea9ERvctnWgd259IfiAcinMCntrxEZ07fgAAt7iMAUTSf/////////8AAAABAAAAAAAAAAEAAAAAAAAAAA==";

        // Act
        var decodedLedgerEntryChange = LedgerEntries.LedgerEntryChange.FromXdrBase64(change);

        // Assert
        Assert.IsInstanceOfType(decodedLedgerEntryChange, typeof(LedgerEntryState));
        var stateLedger = (LedgerEntryState)decodedLedgerEntryChange;
        Assert.IsNotNull(stateLedger.State.LedgerExtensionV1);
        Assert.IsNull(stateLedger.State.LedgerExtensionV1.SponsoringId);
    }

    /// <summary>
    ///     Verifies that a v1 extension with a sponsor still resolves the sponsor account ID.
    /// </summary>
    [TestMethod]
    public void FromXdrBase64_LedgerEntryWithV1ExtensionSponsor_SponsoringIdIsDecoded()
    {
        // Arrange
        var sponsor = KeyPair.Random();
        var xdrLedgerEntry = CreateDummyLedgerEntry();
        xdrLedgerEntry.Ext = new XdrLedgerEntry.LedgerEntryExt
        {
            Discriminant = 1,
            V1 = new StellarDotnetSdk.Xdr.LedgerEntryExtensionV1
            {
                SponsoringID = new SponsorshipDescriptor
                {
                    InnerValue = new AccountID(sponsor.XdrPublicKey),
                },
                Ext = new StellarDotnetSdk.Xdr.LedgerEntryExtensionV1.LedgerEntryExtensionV1Ext
                {
                    Discriminant = 0,
                },
            },
        };
        var os = new XdrDataOutputStream();
        XdrLedgerEntry.Encode(os, xdrLedgerEntry);
        var xdrBase64 = Convert.ToBase64String(os.ToArray());

        // Act
        var decodedXdr = XdrLedgerEntry.Decode(new XdrDataInputStream(Convert.FromBase64String(xdrBase64)));
        var decodedLedgerEntry = LedgerEntries.LedgerEntry.FromXdr(decodedXdr);

        // Assert
        Assert.IsNotNull(decodedLedgerEntry.LedgerExtensionV1);
        Assert.IsNotNull(decodedLedgerEntry.LedgerExtensionV1.SponsoringId);
        Assert.AreEqual(sponsor.AccountId, decodedLedgerEntry.LedgerExtensionV1.SponsoringId.AccountId);
    }

    private static void AssertEqualLedgerDataEntries(DataEntry xdrEntry, LedgerEntryData entry)
    {
        CollectionAssert.AreEqual(xdrEntry.AccountID.InnerValue.Ed25519.InnerValue,
            entry.Account.PublicKey);
        Assert.AreEqual(xdrEntry.DataName.InnerValue, entry.DataName);
        CollectionAssert.AreEqual(xdrEntry.DataValue.InnerValue, entry.DataValue);
    }

    private static XdrLedgerEntry CreateDummyLedgerEntry()
    {
        var random = new Random();
        var randomInt = random.Next(100, 10000);
        return new XdrLedgerEntry
        {
            Ext = new XdrLedgerEntry.LedgerEntryExt
            {
                Discriminant = 0,
            },
            LastModifiedLedgerSeq = new Uint32(13000),
            Data = new XdrLedgerEntry.LedgerEntryData
            {
                Discriminant = LedgerEntryType.Create(LedgerEntryType.LedgerEntryTypeEnum.DATA),
                Data = new DataEntry
                {
                    Ext = new DataEntry.DataEntryExt
                    {
                        Discriminant = 0,
                    },
                    AccountID = new AccountID(KeyPair.Random().XdrPublicKey),
                    DataName = new String64("HomeDomain"),
                    DataValue = new DataValue
                    {
                        InnerValue = Encoding.Default.GetBytes(randomInt.ToString()),
                    },
                },
            },
        };
    }
}