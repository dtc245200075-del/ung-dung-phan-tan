using System.Net;
using System.Net.Http.Json;

var baseUrl = args.Length > 0 ? args[0] : "http://localhost:5000";
using var httpClient = new HttpClient { BaseAddress = new Uri(baseUrl) };

Console.WriteLine($"=== BẮT ĐẦU CLIENT (API: {baseUrl}) ===\n");

// 1. GET /jobs: in danh sách job
Console.WriteLine("1. Gửi GET /jobs:");
var getJobsResponse = await httpClient.GetAsync("/jobs");
if (getJobsResponse.IsSuccessStatusCode)
{
    var jobs = await getJobsResponse.Content.ReadFromJsonAsync<List<JobDto>>() ?? [];
    Console.WriteLine($"   Số lượng job hiện có: {jobs.Count}");
    foreach (var j in jobs)
    {
        Console.WriteLine($"   - Job {j.Id}: FileId={j.FileId}, Type={j.ProcessingType}, Status={j.Status}");
    }
}
else
{
    await PrintApiErrorAsync(getJobsResponse);
    return;
}

// 2. POST /files đăng ký một tệp mẫu
Console.WriteLine("\n2. Gửi POST /files (đăng ký tệp mẫu):");
var newFile = new CreateFileRequest("report_2026.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 1048576);
var createFileResponse = await httpClient.PostAsJsonAsync("/files", newFile);
if (createFileResponse.StatusCode != HttpStatusCode.Created)
{
    await PrintApiErrorAsync(createFileResponse);
    return;
}
var fileDto = await createFileResponse.Content.ReadFromJsonAsync<FileDto>();
Console.WriteLine($"   201 Created -> Id: {fileDto!.Id}, FileName: {fileDto.FileName}, Size: {fileDto.Size} bytes");

// 3. POST /jobs với FileId vừa nhận, ProcessingType = "Thumbnail"
Console.WriteLine("\n3. Gửi POST /jobs (tạo job Thumbnail):");
var newJob = new CreateJobRequest(fileDto.Id, "Thumbnail");
var createJobResponse = await httpClient.PostAsJsonAsync("/jobs", newJob);
if (createJobResponse.StatusCode != HttpStatusCode.Created)
{
    await PrintApiErrorAsync(createJobResponse);
    return;
}
var jobDto = await createJobResponse.Content.ReadFromJsonAsync<JobDto>();
Console.WriteLine($"   201 Created -> Id: {jobDto!.Id}, FileId: {jobDto.FileId}, Type: {jobDto.ProcessingType}, Status: {jobDto.Status}");

// 4. GET /jobs/{id} đọc lại job vừa tạo, in Status (kỳ vọng Pending)
Console.WriteLine($"\n4. Gửi GET /jobs/{jobDto.Id} (đọc lại job vừa tạo):");
var getJobResponse = await httpClient.GetAsync($"/jobs/{jobDto.Id}");
if (getJobResponse.IsSuccessStatusCode)
{
    var retrievedJob = await getJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   200 OK -> Job Id: {retrievedJob!.Id}, Status: {retrievedJob.Status} (kỳ vọng: Pending)");
}
else
{
    await PrintApiErrorAsync(getJobResponse);
    return;
}

// 5. Quan sát lỗi có chủ đích, in (int)StatusCode và ApiError
Console.WriteLine("\n5. Quan sát lỗi có chủ đích:");

// 5.1 POST /jobs với ProcessingType không hợp lệ (kỳ vọng 400 INVALID_PROCESSING_TYPE)
Console.WriteLine("   a) POST /jobs với ProcessingType = 'Watermark' (không hợp lệ):");
var invalidJob = new CreateJobRequest(fileDto.Id, "Watermark");
var invalidJobResponse = await httpClient.PostAsJsonAsync("/jobs", invalidJob);
Console.WriteLine($"      Mã trạng thái: {(int)invalidJobResponse.StatusCode}");
Console.Write("      ApiError: ");
await PrintApiErrorAsync(invalidJobResponse);

// 5.2 GET /jobs/{Guid.NewGuid()} (kỳ vọng 404 JOB_NOT_FOUND)
var nonExistentJobId = Guid.NewGuid();
Console.WriteLine($"\n   b) GET /jobs/{nonExistentJobId} (job không tồn tại):");
var notFoundJobResponse = await httpClient.GetAsync($"/jobs/{nonExistentJobId}");
Console.WriteLine($"      Mã trạng thái: {(int)notFoundJobResponse.StatusCode}");
Console.Write("      ApiError: ");
await PrintApiErrorAsync(notFoundJobResponse);

// 5.3 GET /files/{fileId}/result (kỳ vọng 404 RESULT_NOT_READY)
Console.WriteLine($"\n   c) GET /files/{fileDto.Id}/result (kết quả chưa sẵn sàng):");
var resultResponse = await httpClient.GetAsync($"/files/{fileDto.Id}/result");
Console.WriteLine($"      Mã trạng thái: {(int)resultResponse.StatusCode}");
Console.Write("      ApiError: ");
await PrintApiErrorAsync(resultResponse);

Console.WriteLine("\n=== HOÀN TẤT CLIENT ===");

static async Task PrintApiErrorAsync(HttpResponseMessage response)
{
    var error = await response.Content.ReadFromJsonAsync<ApiError>();
    if (error is not null)
    {
        Console.WriteLine($"{error.Code}: {error.Message}");
    }
    else
    {
        Console.WriteLine($"{(int)response.StatusCode}: {response.ReasonPhrase}");
    }
}

// DTO records
record CreateFileRequest(string FileName, string ContentType, long Size);
record FileDto(Guid Id, string FileName, string ContentType, long Size, DateTimeOffset UploadedAt);
record CreateJobRequest(Guid FileId, string ProcessingType);
record JobDto(Guid Id, Guid FileId, string ProcessingType, string Status, string? ResultPath, string? ErrorMessage, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
record FileResultDto(Guid FileId, Guid JobId, string ResultPath);
record ApiError(string Code, string Message);
