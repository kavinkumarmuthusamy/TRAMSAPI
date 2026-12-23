using TRAMSAPI.Application.DTOs.Uploads;

namespace TRAMSAPI.Web.Common;

internal sealed class OpenedUploadScope : IAsyncDisposable
{
    private readonly List<Stream> _streams = new();

    public FileUploadInput? Track(IFormFile? file)
    {
        if (file == null || file.Length <= 0)
        {
            return null;
        }

        var stream = file.OpenReadStream();
        _streams.Add(stream);

        return new FileUploadInput
        {
            Stream = stream,
            FileName = file.FileName,
            ContentType = file.ContentType ?? "application/octet-stream",
            Length = file.Length
        };
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var stream in _streams)
        {
            await stream.DisposeAsync();
        }
        _streams.Clear();
    }
}
