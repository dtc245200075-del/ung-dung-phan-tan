using System.Net;
using System.Net.Http.Json;
using System.Text;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

var baseUrl = args.Length > 0 ? args[0] : "http://localhost:5000";
using var httpClient = new HttpClient { BaseAddress = new Uri(baseUrl) };

Guid? lastFileId = null;
Guid? lastJobId = null;

Console.WriteLine($"=== FILE PROCESSING CONSOLE CLIENT (API: {baseUrl}) ===");

while (true)
{
    Console.WriteLine("\n--- MENU THAO TÁC ---");
    Console.WriteLine("1. Đăng ký tệp mới (POST /files)");
    Console.WriteLine("2. Tạo job xử lý (POST /jobs)");
    Console.WriteLine("3. Tra cứu một job theo Id (GET /jobs/{id})");
    Console.WriteLine("4. Xem danh sách tất cả job (GET /jobs)");
    Console.WriteLine("5. Lấy kết quả xử lý của tệp (GET /files/{id}/result)");
    Console.WriteLine("6. Chạy nhanh kịch bản mẫu tự động (Mã nguồn 2.4)");
    Console.WriteLine("0. Thoát");
    Console.Write("Chọn chức năng (0-6): ");

    var choice = Console.ReadLine()?.Trim();
    if (choice is null || choice == "0")
    {
        Console.WriteLine("Đã thoát Console Client.");
        break;
    }

    try
    {
        switch (choice)
        {
            case "1":
                lastFileId = await RegisterFileInteractiveAsync(httpClient) ?? lastFileId;
                break;
            case "2":
                lastJobId = await CreateJobInteractiveAsync(httpClient, lastFileId) ?? lastJobId;
                break;
            case "3":
                await GetJobByIdInteractiveAsync(httpClient, lastJobId);
                break;
            case "4":
                await ListJobsAsync(httpClient);
                break;
            case "5":
                await GetFileResultInteractiveAsync(httpClient, lastFileId);
                break;
            case "6":
                (var demoFileId, var demoJobId) = await RunAutoDemoAsync(httpClient);
                lastFileId = demoFileId ?? lastFileId;
                lastJobId = demoJobId ?? lastJobId;
                break;
            default:
                Console.WriteLine("Lựa chọn không hợp lệ. Vui lòng nhập số từ 0 đến 6.");
                break;
        }
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"Lỗi kết nối tới API ({baseUrl}): {ex.Message}");
    }
}

static async Task<Guid?> RegisterFileInteractiveAsync(HttpClient httpClient)
{
    Console.Write("Nhập tên tệp (ví dụ: bao_cao.pdf, để trống để thử lỗi 400): ");
    var fileName = Console.ReadLine() ?? string.Empty;

    Console.Write("Nhập Content-Type (mặc định: application/octet-stream): ");
    var contentType = Console.ReadLine()?.Trim() ?? string.Empty;

    Console.Write("Nhập kích thước tệp (bytes, ví dụ: 1024, nhập <= 0 để thử lỗi 400): ");
    var sizeText = Console.ReadLine()?.Trim();
    if (!long.TryParse(sizeText, out var size))
    {
        size = 0;
    }

    var response = await httpClient.PostAsJsonAsync("/files", new CreateFileRequest(fileName, contentType, size));
    Console.WriteLine($"Mã trạng thái: {(int)response.StatusCode}");
    if (response.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(response);
        return null;
    }

    var file = await response.Content.ReadFromJsonAsync<FileDto>();
    Console.WriteLine($"Đã đăng ký tệp -> Id: {file!.Id}, FileName: {file.FileName}, ContentType: {file.ContentType}, Size: {file.Size} bytes");
    return file.Id;
}

static async Task<Guid?> CreateJobInteractiveAsync(HttpClient httpClient, Guid? defaultFileId)
{
    var fileId = ReadGuidOrDefault("Nhập FileId", defaultFileId);
    if (fileId is null)
    {
        return null;
    }

    Console.Write("Nhập ProcessingType (Convert | Thumbnail | Compress, nhập khác để thử lỗi 400): ");
    var processingType = Console.ReadLine() ?? string.Empty;

    var response = await httpClient.PostAsJsonAsync("/jobs", new CreateJobRequest(fileId.Value, processingType));
    Console.WriteLine($"Mã trạng thái: {(int)response.StatusCode}");
    if (response.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(response);
        return null;
    }

    var job = await response.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"Đã tạo job -> Id: {job!.Id}, FileId: {job.FileId}, Type: {job.ProcessingType}, Status: {job.Status}");
    return job.Id;
}

static async Task GetJobByIdInteractiveAsync(HttpClient httpClient, Guid? defaultJobId)
{
    var jobId = ReadGuidOrDefault("Nhập JobId", defaultJobId);
    if (jobId is null)
    {
        return;
    }

    var response = await httpClient.GetAsync($"/jobs/{jobId.Value}");
    Console.WriteLine($"Mã trạng thái: {(int)response.StatusCode}");
    if (!response.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(response);
        return;
    }

    var job = await response.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"Job -> Id: {job!.Id}, FileId: {job.FileId}, Type: {job.ProcessingType}, Status: {job.Status}, CreatedAt: {job.CreatedAt:O}");
}

static async Task ListJobsAsync(HttpClient httpClient)
{
    var response = await httpClient.GetAsync("/jobs");
    Console.WriteLine($"Mã trạng thái: {(int)response.StatusCode}");
    if (!response.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(response);
        return;
    }

    var jobs = await response.Content.ReadFromJsonAsync<List<JobDto>>() ?? [];
    Console.WriteLine($"Số lượng job hiện có: {jobs.Count}");
    foreach (var j in jobs)
    {
        Console.WriteLine($"- Job {j.Id}: FileId={j.FileId}, Type={j.ProcessingType}, Status={j.Status}");
    }
}

static async Task GetFileResultInteractiveAsync(HttpClient httpClient, Guid? defaultFileId)
{
    var fileId = ReadGuidOrDefault("Nhập FileId cần lấy kết quả", defaultFileId);
    if (fileId is null)
    {
        return;
    }

    var response = await httpClient.GetAsync($"/files/{fileId.Value}/result");
    Console.WriteLine($"Mã trạng thái: {(int)response.StatusCode}");
    if (!response.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(response);
        return;
    }

    var result = await response.Content.ReadFromJsonAsync<FileResultDto>();
    Console.WriteLine($"Kết quả -> FileId: {result!.FileId}, JobId: {result.JobId}, ResultPath: {result.ResultPath}");
}

static Guid? ReadGuidOrDefault(string label, Guid? defaultValue)
{
    var prompt = defaultValue.HasValue
        ? $"{label} (Enter dùng {defaultValue.Value}, gõ 'random' để thử Guid không tồn tại): "
        : $"{label} (gõ 'random' để thử Guid không tồn tại): ";
    Console.Write(prompt);

    var input = Console.ReadLine()?.Trim();
    if (string.IsNullOrEmpty(input))
    {
        if (defaultValue.HasValue)
        {
            return defaultValue.Value;
        }

        Console.WriteLine("Bạn chưa nhập Guid.");
        return null;
    }

    if (input.Equals("random", StringComparison.OrdinalIgnoreCase))
    {
        var randomId = Guid.NewGuid();
        Console.WriteLine($"Đang dùng Guid ngẫu nhiên: {randomId}");
        return randomId;
    }

    if (Guid.TryParse(input, out var parsed))
    {
        return parsed;
    }

    Console.WriteLine("Định dạng Guid không hợp lệ.");
    return null;
}

static async Task<(Guid? FileId, Guid? JobId)> RunAutoDemoAsync(HttpClient httpClient)
{
    Console.WriteLine("\n=== CHẠY KỊCH BẢN MẪU TỰ ĐỘNG ===\n");

    Console.WriteLine("1. Gửi GET /jobs:");
    var getJobsResponse = await httpClient.GetAsync("/jobs");
    if (!getJobsResponse.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(getJobsResponse);
        return (null, null);
    }

    var jobs = await getJobsResponse.Content.ReadFromJsonAsync<List<JobDto>>() ?? [];
    Console.WriteLine($"   Số lượng job hiện có: {jobs.Count}");
    foreach (var j in jobs)
    {
        Console.WriteLine($"   - Job {j.Id}: FileId={j.FileId}, Type={j.ProcessingType}, Status={j.Status}");
    }

    Console.WriteLine("\n2. Gửi POST /files (đăng ký tệp mẫu):");
    var newFile = new CreateFileRequest("report_2026.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 1048576);
    var createFileResponse = await httpClient.PostAsJsonAsync("/files", newFile);
    if (createFileResponse.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(createFileResponse);
        return (null, null);
    }

    var fileDto = await createFileResponse.Content.ReadFromJsonAsync<FileDto>();
    Console.WriteLine($"   201 Created -> Id: {fileDto!.Id}, FileName: {fileDto.FileName}, Size: {fileDto.Size} bytes");

    Console.WriteLine("\n3. Gửi POST /jobs (tạo job Thumbnail):");
    var createJobResponse = await httpClient.PostAsJsonAsync("/jobs", new CreateJobRequest(fileDto.Id, "Thumbnail"));
    if (createJobResponse.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(createJobResponse);
        return (fileDto.Id, null);
    }

    var jobDto = await createJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   201 Created -> Id: {jobDto!.Id}, FileId: {jobDto.FileId}, Type: {jobDto.ProcessingType}, Status: {jobDto.Status}");

    Console.WriteLine($"\n4. Gửi GET /jobs/{jobDto.Id} (đọc lại job vừa tạo):");
    var getJobResponse = await httpClient.GetAsync($"/jobs/{jobDto.Id}");
    if (!getJobResponse.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(getJobResponse);
        return (fileDto.Id, jobDto.Id);
    }

    var retrievedJob = await getJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   200 OK -> Job Id: {retrievedJob!.Id}, Status: {retrievedJob.Status} (kỳ vọng: Pending)");

    Console.WriteLine("\n5. Quan sát lỗi có chủ đích:");

    Console.WriteLine("   a) POST /jobs với ProcessingType = 'Watermark' (không hợp lệ):");
    var invalidJobResponse = await httpClient.PostAsJsonAsync("/jobs", new CreateJobRequest(fileDto.Id, "Watermark"));
    Console.WriteLine($"      Mã trạng thái: {(int)invalidJobResponse.StatusCode}");
    Console.Write("      ApiError: ");
    await PrintApiErrorAsync(invalidJobResponse);

    var nonExistentJobId = Guid.NewGuid();
    Console.WriteLine($"\n   b) GET /jobs/{nonExistentJobId} (job không tồn tại):");
    var notFoundJobResponse = await httpClient.GetAsync($"/jobs/{nonExistentJobId}");
    Console.WriteLine($"      Mã trạng thái: {(int)notFoundJobResponse.StatusCode}");
    Console.Write("      ApiError: ");
    await PrintApiErrorAsync(notFoundJobResponse);

    Console.WriteLine($"\n   c) GET /files/{fileDto.Id}/result (kết quả chưa sẵn sàng):");
    var resultResponse = await httpClient.GetAsync($"/files/{fileDto.Id}/result");
    Console.WriteLine($"      Mã trạng thái: {(int)resultResponse.StatusCode}");
    Console.Write("      ApiError: ");
    await PrintApiErrorAsync(resultResponse);

    Console.WriteLine("\n=== HOÀN TẤT KỊCH BẢN MẪU ===");
    return (fileDto.Id, jobDto.Id);
}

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
