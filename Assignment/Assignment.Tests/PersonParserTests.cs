namespace Assignment.Tests;

[TestClass]
public class PersonParserTests
{
    private readonly string _sampleCsv = "FirstName,LastName,EmailAddress,ZipCode\n" + //1
        "Jane,Doe,jane.doe@example.com,99201\n" +//2
        "John,Smith,john.smith@example.org,98101\n" +//3
        "Bad,Email,not-an-email,99201\n" +//4
        "Short,Zip,short.zip@example.com,9921\n" +//5
        ",MissingFirst,missing.first@example.com,99201\n" +//6
        "MissingLast,,missing.last@example.com,99201\n" +//7
        "Extra,Fields,extra@example.com,99201,ExtraCol\n" + //8
        "Missing,Email,,99201\n" +//9
        "Missing,Zip,no@zip.com,";//10


    [TestMethod]
    public void PersonParserCsvWithBadRows()
    {
        ParseResult result = PersonParser.ParseCsv(_sampleCsv);
        Assert.HasCount(2, result.People);
        Assert.HasCount(7, result.Rejections);

        Assert.Contains(p =>
            p.LineNumber == 2 &&
            p.FirstName == "Jane" &&
            p.LastName == "Doe" &&
            p.EmailAddress == "jane.doe@example.com" &&
            p.ZipCode == "99201", result.People);

        Assert.Contains(p =>
            p.LineNumber == 3 &&
            p.FirstName == "John" &&
            p.LastName == "Smith" &&
            p.EmailAddress == "john.smith@example.org" &&
            p.ZipCode == "98101", result.People);

        Assert.Contains(r => r.LineNumber == 4 && r.Reason == Reasons.EmailInvalidFormat, result.Rejections);
        Assert.Contains(r => r.LineNumber == 5 && r.Reason == Reasons.ZipInvalidFormat, result.Rejections);
        Assert.Contains(r => r.LineNumber == 6 && r.Reason == Reasons.FirstNameRequired, result.Rejections);
        Assert.Contains(r => r.LineNumber == 7 && r.Reason == Reasons.LastNameRequired, result.Rejections);
        Assert.Contains(r => r.LineNumber == 8 && r.Reason == Reasons.WrongFieldCount, result.Rejections);
        Assert.Contains(r => r.LineNumber == 9 && r.Reason == Reasons.EmailRequired, result.Rejections);
        Assert.Contains(r => r.LineNumber == 10 && r.Reason == Reasons.ZipRequired, result.Rejections);
    }
}
