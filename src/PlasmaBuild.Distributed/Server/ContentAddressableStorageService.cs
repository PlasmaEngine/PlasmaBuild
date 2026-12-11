using Google.Protobuf;
using Grpc.Core;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.CAS;
using PlasmaBuild.Distributed.Protos;

namespace PlasmaBuild.Distributed.Server;

/// <summary>
/// Exposes the coordinator's local content store over the REAPI-compatible
/// batch CAS surface used by loopback build clients.
/// </summary>
public sealed class PlasmaBuildContentAddressableStorageService
    : ContentAddressableStorage.ContentAddressableStorageBase
{
    private readonly LocalContentAddressableStorage _storage;

    public PlasmaBuildContentAddressableStorageService(LocalContentAddressableStorage storage)
    {
        _storage = storage;
    }

    public override async Task<FindMissingBlobsResponse> FindMissingBlobs(
        FindMissingBlobsRequest request,
        ServerCallContext context)
    {
        var response = new FindMissingBlobsResponse();
        var digests = request.BlobDigests.Select(ToCoreDigest).ToList();
        var missing = await _storage.FindMissingAsync(digests, context.CancellationToken);
        response.MissingBlobDigests.AddRange(missing.Select(ToProtoDigest));
        return response;
    }

    public override async Task<BatchUpdateBlobsResponse> BatchUpdateBlobs(
        BatchUpdateBlobsRequest request,
        ServerCallContext context)
    {
        var response = new BatchUpdateBlobsResponse();
        foreach (var update in request.Requests)
        {
            var item = new UpdateBlobResponse { Digest = update.Digest };
            try
            {
                await using var stream = new MemoryStream(update.Data.ToByteArray(), writable: false);
                var stored = await _storage.UploadAsync(stream, update.Data.Length, context.CancellationToken);
                var expected = ToCoreDigest(update.Digest);
                if (stored != expected)
                {
                    item.StatusCode = 3;
                    item.ErrorMessage = "Blob digest does not match its content.";
                }
            }
            catch (Exception exception)
            {
                item.StatusCode = 13;
                item.ErrorMessage = exception.Message;
            }
            response.Responses.Add(item);
        }
        return response;
    }

    public override async Task<BatchReadBlobsResponse> BatchReadBlobs(
        BatchReadBlobsRequest request,
        ServerCallContext context)
    {
        var response = new BatchReadBlobsResponse();
        foreach (var digest in request.Digests)
        {
            var item = new ReadBlobResponse { Digest = digest };
            try
            {
                await using var stream = await _storage.DownloadAsync(
                    ToCoreDigest(digest), context.CancellationToken);
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory, context.CancellationToken);
                item.Data = ByteString.CopyFrom(memory.GetBuffer(), 0, checked((int)memory.Length));
            }
            catch (FileNotFoundException exception)
            {
                item.StatusCode = 5;
                item.ErrorMessage = exception.Message;
            }
            catch (Exception exception)
            {
                item.StatusCode = 13;
                item.ErrorMessage = exception.Message;
            }
            response.Responses.Add(item);
        }
        return response;
    }

    public override async Task<Protos.StorageStatistics> GetStatistics(
        GetStorageStatisticsRequest request,
        ServerCallContext context)
    {
        var statistics = await _storage.GetStatisticsAsync(context.CancellationToken);
        return new Protos.StorageStatistics
        {
            TotalBlobs = statistics.TotalBlobs,
            TotalSizeBytes = statistics.TotalSizeBytes,
            UploadCount = statistics.UploadCount,
            DownloadCount = statistics.DownloadCount
        };
    }

    private static ContentDigest ToCoreDigest(Digest digest) =>
        new(digest.Hash, digest.SizeBytes);

    private static Digest ToProtoDigest(ContentDigest digest) =>
        new() { Hash = digest.Hash, SizeBytes = digest.Size };
}
