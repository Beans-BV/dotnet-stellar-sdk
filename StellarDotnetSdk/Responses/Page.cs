using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace StellarDotnetSdk.Responses;

/// <summary>
///     Represents a paginated page of objects from the Horizon API.
///     Used to navigate through large result sets using cursor-based pagination.
/// </summary>
/// <typeparam name="T">The type of records contained in this page.</typeparam>
public sealed class Page<T> : Response
{
    /// <summary>
    ///     The embedded records container for HAL JSON format.
    /// </summary>
    [JsonPropertyName("_embedded")]
    public required EmbeddedRecords Embedded { get; init; }

    /// <summary>
    ///     The list of records in this page.
    /// </summary>
    public List<T> Records => Embedded.Records;

    /// <summary>
    ///     Navigation links for this page.
    /// </summary>
    [JsonPropertyName("_links")]
    public PageLinks<T>? Links { get; init; }

    /// <summary>
    ///     The previous page of results or null when there is no more results
    /// </summary>
    /// <inheritdoc cref="NextPage" path="/remarks" />
    /// <inheritdoc cref="NextPage" path="/exception" />
    public Task<Page<T>>? PreviousPage()
    {
        return Follow(Links?.Prev);
    }

    /// <summary>
    ///     The next page of results or null when there is no more results
    /// </summary>
    /// <remarks>
    ///     The request goes through the <see cref="System.Net.Http.HttpClient" /> that fetched this page, so its
    ///     authentication, default headers and resilience pipeline apply to every page, and it can fail the same
    ///     ways the request for this page could. It goes to the scheme, host and port this page was fetched from,
    ///     whatever the link's href names, so a link cannot send the client's credentials to another host or over
    ///     plain HTTP; a relative href is resolved against the URI this page was fetched from. A redirect from that
    ///     server is followed by the client's handler as for any other request, with the client's default headers
    ///     other than <c>Authorization</c>, which the .NET handlers drop on a redirect; give the client a handler
    ///     with <c>AllowAutoRedirect = false</c> to refuse redirects. A page the SDK did not fetch (for example, one
    ///     you deserialized yourself) is followed with a new client, to the href as it is. A page whose client has
    ///     been disposed (a <see cref="Server" /> disposes a client it created when it is disposed) is followed with
    ///     a new client too, still to the scheme, host and port it was fetched from, but without the client's
    ///     authentication, headers and resilience pipeline, so page through before disposing the client.
    /// </remarks>
    /// <exception cref="Exceptions.ClientProtocolException">
    ///     Thrown by the returned task when the response body is empty, or holds the JSON literal <c>null</c>.
    /// </exception>
    public Task<Page<T>>? NextPage()
    {
        return Follow(Links?.Next);
    }

    private Task<Page<T>>? Follow(Link<Page<T>>? link)
    {
        if (link is null)
        {
            return null;
        }

        return HttpClient is null || RequestUri is null
            ? link.Follow()
            : FollowWithFetchingClient(link, HttpClient, RequestUri);
    }

    private static async Task<Page<T>> FollowWithFetchingClient(Link<Page<T>> link,
        System.Net.Http.HttpClient httpClient, Uri origin)
    {
        try
        {
            return await link.FollowOnOrigin(httpClient, origin).ConfigureAwait(false);
        }
        catch (ObjectDisposedException) when (IsDisposed(httpClient))
        {
            // The caller disposed the client before paging on (for example, a page returned from a using block around
            // its Server). Page on with a new client, still pinned to the origin, rather than break that code in a
            // patch release: a behavioral break ships in a patch only with a fallback, which the next major removes.
            // The filter asks the client itself rather than matching the exception's ObjectName, which names only a
            // type: a handler that calls another, disposed HttpClient throws with the same name, and that failure
            // must surface instead of the request going out again without the client's configuration. Remove in
            // 18.0.0 (https://github.com/Beans-BV/dotnet-stellar-sdk/issues/302).
            return await link.FollowOnOrigin(new System.Net.Http.HttpClient(), origin).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Whether <paramref name="httpClient" /> itself has been disposed. HttpClient has no public flag for it, but
    ///     its <see cref="System.Net.Http.HttpClient.Timeout" /> setter checks disposal before it checks whether a
    ///     request has been sent (writing back the current value passes its range check): it throws
    ///     <see cref="ObjectDisposedException" /> on a disposed client and <see cref="InvalidOperationException" /> on
    ///     one that has sent a request, as the client that fetched a page has, so the write never takes effect.
    /// </summary>
    private static bool IsDisposed(System.Net.Http.HttpClient httpClient)
    {
        try
        {
            httpClient.Timeout = httpClient.Timeout;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Container for embedded records in HAL JSON format.
    /// </summary>
    public sealed class EmbeddedRecords
    {
        /// <summary>
        ///     The list of records in this page.
        /// </summary>
        [JsonPropertyName("records")]
        public required List<T> Records { get; init; }
    }

    /// <summary>
    ///     Navigation links for paginated responses.
    /// </summary>
    public sealed class PageLinks<T>
    {
        /// <summary>
        ///     Link to the next page of results.
        /// </summary>
        public required Link<Page<T>> Next { get; init; }

        /// <summary>
        ///     Link to the previous page of results.
        /// </summary>
        public required Link<Page<T>> Prev { get; init; }

        /// <summary>
        ///     Link to this page.
        /// </summary>
        public required Link<Page<T>> Self { get; init; }
    }
}