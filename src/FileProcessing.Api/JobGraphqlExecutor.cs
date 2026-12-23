using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FileProcessing.Api.Data;
using Microsoft.EntityFrameworkCore;

// Bộ thực thi GraphQL tối giản dùng biểu thức chính quy, chỉ hỗ trợ truy vấn đọc danh sách job.
// Không dùng cho môi trường sản xuất; một thư viện GraphQL thật (lược đồ có kiểu, bộ phân giải,
// kiểm tra truy vấn, giới hạn độ sâu và độ phức tạp) sẽ thay thế lớp này khi cần.
// Lớp được giữ tách biệt để có thể thay thế mà không làm thay đổi endpoint và phần REST/SignalR.
public sealed class JobGraphqlExecutor
{
    public static readonly HashSet<string> SupportedJobFields = new(StringComparer.Ordinal)
    {
        "id",
        "fileId",
        "fileName",
        "processingType",
        "status",
        "resultPath",
        "errorMessage",
        "createdAt",
        "updatedAt"
    };

    private static readonly Regex QueryPattern = new(
        @"^query\s*\{\s*jobs\s*\{\s*([^}]+?)\s*\}\s*\}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly AppDbContext _db;

    public JobGraphqlExecutor(AppDbContext db)
    {
        _db = db;
    }

    public async Task<GraphqlResponse> ExecuteAsync(
        string? query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return GraphqlResponse.FromError("Truy van GraphQL khong duoc rong.");
        }

        var normalized = Regex.Replace(query.Trim(), @"\s+", " ");
        var match = QueryPattern.Match(normalized);
        if (!match.Success)
        {
            return GraphqlResponse.FromError("Truy van can co dang: query { jobs { id status } }.");
        }

        var requestedFields = match.Groups[1].Value
            .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (requestedFields.Length == 0)
        {
            return GraphqlResponse.FromError("Truy van can co dang: query { jobs { id status } }.");
        }

        var unsupportedFields = requestedFields
            .Where(field => !SupportedJobFields.Contains(field))
            .ToArray();

        if (unsupportedFields.Length > 0)
        {
            return GraphqlResponse.FromError($"Truong khong ho tro: {string.Join(", ", unsupportedFields)}.");
        }

        var jobsSnapshot = await _db.Jobs
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var fileNameById = await _db.Files
            .AsNoTracking()
            .ToDictionaryAsync(f => f.Id, f => f.FileName, cancellationToken);

        var projectedJobs = new List<Dictionary<string, object?>>(jobsSnapshot.Count);

        foreach (var job in jobsSnapshot)
        {
            var fileName = fileNameById.GetValueOrDefault(job.FileId, string.Empty);
            var item = new Dictionary<string, object?>(requestedFields.Length, StringComparer.Ordinal);

            foreach (var field in requestedFields)
            {
                item[field] = field switch
                {
                    "id" => job.Id,
                    "fileId" => job.FileId,
                    "fileName" => fileName,
                    "processingType" => job.ProcessingType,
                    "status" => job.Status,
                    "resultPath" => job.ResultPath,
                    "errorMessage" => job.ErrorMessage,
                    "createdAt" => job.CreatedAt.ToString("O"),
                    "updatedAt" => job.UpdatedAt.ToString("O"),
                    _ => null
                };
            }

            projectedJobs.Add(item);
        }

        return GraphqlResponse.FromData(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["jobs"] = projectedJobs
        });
    }
}

public record GraphqlResponse(Dictionary<string, object?>? Data, string[]? Errors)
{
    [JsonIgnore]
    public bool HasErrors => Errors is { Length: > 0 };

    public static GraphqlResponse FromData(Dictionary<string, object?> data) =>
        new(data, null);

    public static GraphqlResponse FromError(params string[] errors) =>
        new(null, errors);
}
