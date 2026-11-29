namespace Assignment;

public class Importer(HttpClientWrapper httpClient)
{

    public async Task<ParseResult> ImportPeopleAsync(
        string user, CancellationToken cancellationToken = default)
    {
        DownloadResult download = await httpClient.DownloadPeopleCsvAsync(user, cancellationToken).ConfigureAwait(false);

        if (!download.IsSuccess) // this is the same as null checking csv, just more readable
        {
            throw new InvalidOperationException($"Download failed for reason: {download.FailReason} and error {download.Error}", download.Error);
        }

        var parsed = PersonParser.ParseCsv(download.Csv!); //Csv can't be null here
        return parsed;
    }

}