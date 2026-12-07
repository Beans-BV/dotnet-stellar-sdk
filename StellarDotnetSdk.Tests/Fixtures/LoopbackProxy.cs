using System;
using System.Net.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace StellarDotnetSdk.Tests.Fixtures;

/// <summary>
///     Guards the tests that talk to a real loopback socket through a client whose proxy settings they cannot turn
///     off. An <c>http_proxy</c> without a <c>no_proxy</c> entry for loopback would send them to the proxy, and they
///     would fail for a reason that is not the code's.
/// </summary>
internal static class LoopbackProxy
{
    /// <summary>
    ///     Ends the test as inconclusive when a request to <paramref name="uri" /> would go through the default proxy.
    /// </summary>
    public static void SkipIfProxied(Uri uri)
    {
        // GetProxy still names the proxy for a no_proxy address; IsBypassed is what says the request goes direct.
        var proxy = HttpClient.DefaultProxy.GetProxy(uri);
        if (proxy != null && proxy != uri && !HttpClient.DefaultProxy.IsBypassed(uri))
        {
            Assert.Inconclusive($"Requests to {uri} go through the proxy {proxy}; set no_proxy to run this test.");
        }
    }
}
