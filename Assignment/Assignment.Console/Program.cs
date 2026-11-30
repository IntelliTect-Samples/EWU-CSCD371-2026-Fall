using Assignment;

//Setup the HttpClientFactory
var services = new ServiceCollection();

services.AddHttpClient(HttpClientWrapper.ClientName, client =>
{
    client.BaseAddress = new Uri("https://mayhem-marmot-api.livelystone-63fe914c.westus.azurecontainerapps.io");
    //client.Timeout = TimeSpan.FromSeconds(60); //Todo: set timeout if needed
    client.DefaultRequestHeaders.Add("Accept", "text/csv");
});

services.AddTransient<HttpClientWrapper>();

using ServiceProvider provider = services.BuildServiceProvider();
//Get the HttpClientWrapper from the service provider
var httpClientWrapper = provider.GetRequiredService<HttpClientWrapper>();

using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
CancellationToken token = cts.Token;
//hard-coding the user 
var user = "JohnM";

var zipReport = await PeopleZipReport.BuildAsync(httpClientWrapper, user, token);

Console.WriteLine(zipReport.CsvString);
Console.WriteLine("");
Console.WriteLine(zipReport.GetRejectionSummary());

zipReport.SaveCsvToFile("zipReport.csv");
