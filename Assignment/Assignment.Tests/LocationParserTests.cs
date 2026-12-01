namespace Assignment.Tests;

[TestClass]
public class LocationParserTests
{
    private const string _validInput = @"""SPOKANE"",""WA""";

    [TestMethod]
    [DataRow("BAD_DATA")]
    [DataRow(@"""SPOKANE"",""WA"",""USA""")]
    public void LocationParserFailWithoutTwoTokens(string input)
    {
        var result = LocationParser.ParseLocation(input);
        Assert.AreEqual(Reasons.LocationInvalidFormat, result.Error);
        Assert.IsNull(result.Place);
    }

    [TestMethod]
    public void LocationParserSuccessfulParse()
    {
        var result = LocationParser.ParseLocation(_validInput);
        Assert.IsNotNull(result.Place);
        Assert.AreEqual(("SPOKANE", "WA"), result.Place);
        Assert.IsNull(result.Error);
    }

    [TestMethod]
    [DataRow(@""""",""WA""")]
    [DataRow(@"""  "",""WA""")]
    public void LocationParserMissingCityFails(string input)
    {
        var result = LocationParser.ParseLocation(input);
        Assert.AreEqual(Reasons.CityRequired, result.Error);
        Assert.IsNull(result.Place);
    }

    [TestMethod]
    [DataRow(@"""SPOKANE"",""""")]
    [DataRow(@"""SPOKANE"","" """)]
    [DataRow(@"""SPOKANE"",""   """)]
    public void LocationParserMissingStateFails(string input)
    {
        var result = LocationParser.ParseLocation(input);
        Assert.AreEqual(Reasons.StateRequired, result.Error);
        Assert.IsNull(result.Place);
    }

    [TestMethod]
    [DataRow(@"""SPOKANE"",""WASHINGTON""")]
    [DataRow(@"""SPOKANE"",""W""")]
    [DataRow(@"""SPOKANE"",""12""")]
    public void LocationParserInvalidState(string input)
    {
        var result = LocationParser.ParseLocation(input);
        Assert.AreEqual(Reasons.StateInvalidFormat, result.Error);
        Assert.IsNull(result.Place);
    }
}