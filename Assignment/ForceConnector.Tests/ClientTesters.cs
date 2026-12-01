namespace ForceConnector.Tests;

using System.Net;
using System.Text;

using ForceConnector.Core.Generated;
using ForceConnector.Core.Models;
using ForceConnector.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Exercises PeopleClient and LocationClient through the real
/// NSwag-generated client, with a fake HTTP handler standing in for
/// each failure mode of the live endpoints. No test calls the network.
/// </summary>
[TestClass]
public sealed class ClientTesters
{
    private const string PeopleCsv =
        "FirstName,LastName,EmailAddress,ZipCode\r\n" +
        "Mateo,Edwards,mateo@test.com,99201\r\n";

    private static readonly TimeSpan ShortTimeout =
        TimeSpan.FromMilliseconds(200);

    [TestMethod]
    public async Task DownloadPeopleCsvAsyncThrowsForBlankUser()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, PeopleCsv);
        using HttpClient client = CreateHttpClient(handler);

        PeopleClient peopleClient =
            new(new MayhemMarmotClient(client));

        await Assert.ThrowsAsync<ArgumentException>(
            () => peopleClient.DownloadPeopleCsvAsync(
                string.Empty,
                CancellationToken.None));
    }
    [TestMethod]
    public async Task LocationLookupAsyncThrowsForBlankZip()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, "\"SPOKANE\",\"WA\"");
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        await Assert.ThrowsAsync<ArgumentException>(
            () => locationClient.LookupAsync(
                string.Empty,
                CancellationToken.None));
    }

    [TestMethod]
    public async Task DownloadPeopleCsvAsyncReturnsCsvWithoutChaosCode()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, PeopleCsv);
        using HttpClient client = CreateHttpClient(handler);

        PeopleClient peopleClient =
            new(new MayhemMarmotClient(client));

        string csv = await peopleClient.DownloadPeopleCsvAsync(
            "Mateo",
            CancellationToken.None);

        Assert.AreEqual(PeopleCsv, csv);
        Assert.AreEqual("/people/Mateo", handler.LastRequestUri!.AbsolutePath);
        Assert.DoesNotContain("code=", handler.LastRequestUri.Query);
    }

    [TestMethod]
    public async Task DownloadPeopleCsvAsyncThrowsHttpRequestExceptionForServerError()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning((HttpStatusCode)418, string.Empty);
        using HttpClient client = CreateHttpClient(handler);

        PeopleClient peopleClient =
            new(new MayhemMarmotClient(client));

        HttpRequestException exception =
            await Assert.ThrowsAsync<HttpRequestException>(
                () => peopleClient.DownloadPeopleCsvAsync(
                    "Mateo",
                    CancellationToken.None));

        Assert.AreEqual((HttpStatusCode)418, exception.StatusCode);
        Assert.IsInstanceOfType<ApiException>(exception.InnerException);
    }

    [TestMethod]
    public async Task DownloadPeopleCsvAsyncTimesOutHungRequest()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Hanging();
        using HttpClient client = CreateHttpClient(handler);

        PeopleClient peopleClient =
            new(new MayhemMarmotClient(client), ShortTimeout);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => peopleClient.DownloadPeopleCsvAsync(
                "Mateo",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task DownloadPeopleCsvAsyncHonorsCallerCancellation()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Hanging();
        using HttpClient client = CreateHttpClient(handler);
        using CancellationTokenSource cancellation = new();

        PeopleClient peopleClient =
            new(new MayhemMarmotClient(client));

        Task<string> download = peopleClient.DownloadPeopleCsvAsync(
            "Mateo",
            cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => download);
    }

    [TestMethod]
    public async Task LocationLookupAsyncParsesQuotedCityAndState()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, "\"SPOKANE\",\"WA\"");
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        Location location = await locationClient.LookupAsync(
            "99201",
            CancellationToken.None);

        Assert.AreEqual("SPOKANE", location.City);
        Assert.AreEqual("WA", location.State);
        Assert.AreEqual("/people/zip/99201", handler.LastRequestUri!.AbsolutePath);
        Assert.DoesNotContain("code=", handler.LastRequestUri.Query);
    }

    [TestMethod]
    public async Task LocationLookupAsyncThrowsInvalidDataForBadData()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, "BAD_DATA");
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        await Assert.ThrowsAsync<InvalidDataException>(
            () => locationClient.LookupAsync(
                "99201",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task LocationLookupAsyncThrowsInvalidDataForUnterminatedQuote()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, "\"SPOK");
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        await Assert.ThrowsAsync<InvalidDataException>(
            () => locationClient.LookupAsync(
                "99201",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task LocationLookupAsyncThrowsHttpRequestExceptionForServerError()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning((HttpStatusCode)418, string.Empty);
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        HttpRequestException exception =
            await Assert.ThrowsAsync<HttpRequestException>(
                () => locationClient.LookupAsync(
                    "99201",
                    CancellationToken.None));

        Assert.AreEqual((HttpStatusCode)418, exception.StatusCode);
    }

    [TestMethod]
    public async Task LocationLookupAsyncReportsNotFoundForUnknownZip()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.NotFound, string.Empty);
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        HttpRequestException exception =
            await Assert.ThrowsAsync<HttpRequestException>(
                () => locationClient.LookupAsync(
                    "99999",
                    CancellationToken.None));

        Assert.AreEqual(HttpStatusCode.NotFound, exception.StatusCode);
    }

    [TestMethod]
    public async Task LocationLookupAsyncTimesOutHungRequest()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Hanging();
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client), ShortTimeout);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => locationClient.LookupAsync(
                "99201",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task DownloadPeopleCsvAsyncReportsResponseCutOffMidBody()
    {
        using BrokenBodyHandler handler = new();
        using HttpClient client = new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://example.test")
        };

        PeopleClient peopleClient =
            new(new MayhemMarmotClient(client));

        HttpRequestException exception =
            await Assert.ThrowsAsync<HttpRequestException>(
                () => peopleClient.DownloadPeopleCsvAsync(
                    "Mateo",
                    CancellationToken.None));

        Assert.IsInstanceOfType<IOException>(exception.InnerException);
    }

    [TestMethod]
    public async Task LocationLookupAsyncReportsResponseCutOffMidBody()
    {
        using BrokenBodyHandler handler = new();
        using HttpClient client = new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://example.test")
        };

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => locationClient.LookupAsync(
                "99201",
                CancellationToken.None));
    }

    [TestMethod]
    public async Task LocationLookupAsyncDisposesResponseOnSuccess()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning(HttpStatusCode.OK, "\"SPOKANE\",\"WA\"");
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        await locationClient.LookupAsync(
            "99201",
            CancellationToken.None);

        Assert.IsTrue(handler.AllContentDisposed);
    }

    [TestMethod]
    public async Task LocationLookupAsyncDisposesResponseOnFailure()
    {
        using FakeHttpHandler handler = FakeHttpHandler.Returning((HttpStatusCode)418, "boom");
        using HttpClient client = CreateHttpClient(handler);

        LocationClient locationClient =
            new(new MayhemMarmotClient(client));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => locationClient.LookupAsync(
                "99201",
                CancellationToken.None));

        Assert.IsTrue(handler.AllContentDisposed);
    }

    private static HttpClient CreateHttpClient(FakeHttpHandler handler)
    {
        return new HttpClient(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://example.test")
        };
    }
}

/// <summary>
/// Stands in for the live endpoints: either answers every request
/// with a fixed status and body, or never answers (a hung request).
/// </summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _statusCode;
    private readonly string _body;
    private readonly bool _hang;
    private readonly List<TrackingContent> _contents = [];

    private FakeHttpHandler(HttpStatusCode statusCode, string body, bool hang)
    {
        _statusCode = statusCode;
        _body = body;
        _hang = hang;
    }

    public Uri? LastRequestUri { get; private set; }

    public bool AllContentDisposed
    {
        get
        {
            lock (_contents)
            {
                return _contents.Count > 0 && _contents.TrueForAll(content => content.IsDisposed);
            }
        }
    }

    public static FakeHttpHandler Returning(HttpStatusCode statusCode, string body)
    {
        return new FakeHttpHandler(statusCode, body, hang: false);
    }

    public static FakeHttpHandler Hanging()
    {
        return new FakeHttpHandler(HttpStatusCode.OK, string.Empty, hang: true);
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        LastRequestUri = request.RequestUri;

        if (_hang)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        TrackingContent content = new(_body);

        lock (_contents)
        {
            _contents.Add(content);
        }

        return new HttpResponseMessage(_statusCode)
        {
            Content = content,
            RequestMessage = request
        };
    }
}

/// <summary>
/// Answers with a success status, then drops the connection partway
/// through the body, like the live endpoints' "Exception" mode.
/// </summary>
internal sealed class BrokenBodyHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new BrokenStream()),
                RequestMessage = request
            });
    }
}

/// <summary>
/// A stream whose reads fail, the way a dropped connection does.
/// </summary>
internal sealed class BrokenStream : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        throw new IOException("The response ended prematurely.");
    }

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromException<int>(
            new IOException("The response ended prematurely."));
    }

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return Task.FromException<int>(
            new IOException("The response ended prematurely."));
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Response content that records whether it was disposed.
/// </summary>
internal sealed class TrackingContent : StringContent
{
    public TrackingContent(string body)
        : base(body, Encoding.UTF8, "text/csv")
    {
    }

    public bool IsDisposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }
}
