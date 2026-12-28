using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using StellarDotnetSdk.Exceptions;

namespace StellarDotnetSdk.Requests;

/// <summary>
///     Specifies the ordering direction for paginated Horizon responses.
/// </summary>
public enum OrderDirection
{
    /// <summary>Ascending order (oldest first).</summary>
    ASC,

    /// <summary>Descending order (newest first).</summary>
    DESC,
}

/// <summary>
///     Abstract class for request builders.
/// </summary>
public interface IRequestBuilder<T> where T : class
{
    /// <summary>
    ///     Gets the fully resolved request URI as a string.
    /// </summary>
    string Uri { get; }

    /// <summary>
    ///     Executes an HTTP GET request to the specified URI and deserializes the response.
    /// </summary>
    /// <typeparam name="TZ">The response type to deserialize into.</typeparam>
    /// <param name="uri">The URI to send the request to.</param>
    /// <returns>The deserialized response object.</returns>
    /// <exception cref="ClientProtocolException">
    ///     Thrown when the response body is empty, or holds the JSON literal <c>null</c> and so
    ///     deserializes to no object.
    /// </exception>
    Task<TZ> Execute<TZ>(Uri uri) where TZ : class;

    /// <summary>
    ///     Sets <code>cursor</code> parameter on the request.
    ///     A cursor is a value that points to a specific location in a collection of resources.
    ///     The cursor attribute itself is an opaque value meaning that users should not try to parse it.
    ///     Read https://www.stellar.org/developers/horizon/reference/resources/page.html for more information.
    /// </summary>
    /// <param name="cursor"></param>
    /// <returns></returns>
    T Cursor(string cursor);

    /// <summary>
    ///     Sets <code>limit</code> parameter on the request.
    ///     It defines maximum number of records to return.
    ///     For range and default values check documentation of the endpoint requested.
    /// </summary>
    /// <param name="number"></param>
    /// <returns></returns>
    T Limit(int number);

    /// <summary>
    ///     Sets order parameter on request.
    /// </summary>
    /// <param name="direction"></param>
    /// <returns></returns>
    T Order(OrderDirection direction);

    /// <summary>
    ///     Builds the request URI from the server URI, the path segments and the query parameters set so far.
    /// </summary>
    /// <returns>The request URI.</returns>
    Uri BuildUri();
}

/// <summary>
///     Abstract class for request builders.
/// </summary>
public class RequestBuilder<T> : IRequestBuilder<T> where T : class
{
    /// <summary>
    ///     The URI builder used to construct the request URL with path segments and query parameters.
    /// </summary>
    protected readonly UriBuilder UriBuilder;

    private readonly List<string> _segments;
    private readonly Uri _serverUri;
    private bool _segmentsAdded;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RequestBuilder{T}" /> class.
    /// </summary>
    /// <param name="serverUri">The base Horizon server URI.</param>
    /// <param name="defaultSegment">The default URL path segment for this endpoint.</param>
    /// <param name="httpClient">The HTTP client used for sending requests.</param>
    public RequestBuilder(Uri serverUri, string defaultSegment, HttpClient httpClient)
    {
        _serverUri = serverUri;

        UriBuilder = new UriBuilder(serverUri);
        _segments = new List<string>();

        if (!string.IsNullOrEmpty(defaultSegment))
        {
            // Not escaped: some default paths have more than one segment, for example "paths/strict-send".
            _segments.Add(defaultSegment);
        }

        HttpClient = httpClient;
    }

    /// <summary>
    ///     Gets or sets the HTTP client shared across all request builder instances.
    /// </summary>
    public static HttpClient HttpClient { get; set; }

    /// <inheritdoc />
    public async Task<TZ> Execute<TZ>(Uri uri) where TZ : class
    {
        var responseHandler = new ResponseHandler<TZ>();

        // Read the shared client once, so the response records the client that actually sent the request.
        var httpClient = HttpClient;
        var response = await httpClient.GetAsync(uri);
        return await responseHandler.HandleResponse(response, httpClient, uri);
    }

    /// <summary>
    ///     Gets the fully resolved request URI as a string.
    /// </summary>
    public string Uri => BuildUri().ToString();

    /// <summary>
    ///     Sets <code>cursor</code> parameter on the request.
    ///     A cursor is a value that points to a specific location in a collection of resources.
    ///     The cursor attribute itself is an opaque value meaning that users should not try to parse it.
    ///     Read https://www.stellar.org/developers/horizon/reference/resources/page.html for more information.
    /// </summary>
    /// <param name="cursor"></param>
    /// <returns></returns>
    public virtual T Cursor(string cursor)
    {
        UriBuilder.SetQueryParam("cursor", cursor);

        return this as T;
    }

    /// <summary>
    ///     Sets <code>limit</code> parameter on the request.
    ///     It defines maximum number of records to return.
    ///     For range and default values check documentation of the endpoint requested.
    /// </summary>
    /// <param name="number"></param>
    /// <returns></returns>
    public virtual T Limit(int number)
    {
        UriBuilder.SetQueryParam("limit", number.ToString());

        return this as T;
    }

    /// <summary>
    ///     Sets order parameter on request.
    /// </summary>
    /// <param name="direction"></param>
    /// <returns></returns>
    public virtual T Order(OrderDirection direction)
    {
        UriBuilder.SetQueryParam("order", direction.ToString().ToLower());

        return this as T;
    }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">Thrown when no path segments are set.</exception>
    public Uri BuildUri()
    {
        if (_segments.Count <= 0)
        {
            throw new NotSupportedException("No segments defined.");
        }

        var path = _serverUri.AbsolutePath.TrimEnd('/');

        foreach (var segment in _segments)
        {
            if (!path.EndsWith("/"))
            {
                path += "/";
            }
            path += segment;
        }

        UriBuilder.Path = path;

        return UriBuilder.Uri;
    }

    /// <summary>
    ///     Sets the URL path segments for this request, replacing any default segment. Each value is escaped, so it
    ///     always stays one segment of the path.
    /// </summary>
    /// <param name="segments">The unescaped path segments to set.</param>
    /// <returns>The current <see cref="RequestBuilder{T}" /> instance.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown if a segment is null, empty or whitespace, or is <c>.</c> or <c>..</c>.
    /// </exception>
    /// <exception cref="Exception">Thrown if segments have already been added.</exception>
    protected RequestBuilder<T> SetSegments(params string[] segments)
    {
        if (_segmentsAdded)
        {
            throw new Exception("URL segments have been already added.");
        }

        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment))
            {
                throw new ArgumentException("An ID in the URL path cannot be null, empty or whitespace.",
                    nameof(segments));
            }

            // Escaping does not change these two, and Uri resolves them against the segments before them.
            if (segment is "." or "..")
            {
                throw new ArgumentException($"\"{segment}\" is not a valid ID in the URL path.", nameof(segments));
            }
        }

        _segmentsAdded = true;

        //Remove default segments
        _segments.Clear();

        foreach (var segment in segments)
        {
            _segments.Add(System.Uri.EscapeDataString(segment));
        }

        return this;
    }
}