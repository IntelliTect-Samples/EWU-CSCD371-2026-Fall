namespace Assignment.Tests;

[TestClass]
public sealed class DownloadResultTests
{
    [TestMethod]
    public void SuccessSetsCsvAndHasNoFailureInfo()
    {
        var result = DownloadResult.Success("a,b");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("a,b", result.Csv);
        Assert.IsNull(result.FailReason);
        Assert.IsNull(result.Error);
    }

    [TestMethod]
    public void SuccessEmptyStringIsStillSuccess()
    {
        // IsSuccess is "Csv != null", so an empty body counts as success here.
        // (HttpClientWrapper filters empty bodies before calling Success.)
        var result = DownloadResult.Success("");

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("", result.Csv);
    }

    [TestMethod]
    public void FailWithErrorSetsReasonAndError()
    {
        var error = new InvalidOperationException("boom");

        var result = DownloadResult.Fail("bad things", error);

        Assert.IsFalse(result.IsSuccess);
        Assert.IsNull(result.Csv);
        Assert.AreEqual("bad things", result.FailReason);
        Assert.AreSame(error, result.Error);
    }

    [TestMethod]
    public void FailWithoutErrorLeavesErrorNull()
    {
        var result = DownloadResult.Fail("bad things", null);

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual("bad things", result.FailReason);
        Assert.IsNull(result.Error);
    }

    [TestMethod]
    public void SuccessWithNullReportsFailure()
    {
        // Documents the IsSuccess == (Csv != null) rule; the null-forgiving operator
        // is only here to get past the compiler.
        var result = DownloadResult.Success(null!);

        Assert.IsFalse(result.IsSuccess);
    }
}