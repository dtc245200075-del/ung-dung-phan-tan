using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.SignalR.Client;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

var apiBaseUrl = (args.Length > 0 ? args[0] : "http://localhost:5000").TrimEnd('/');
using var httpClient = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };

Console.WriteLine($"=== BẮT ĐẦU CLIENT SIGNALR (API: {apiBaseUrl}) ===\n");

try
{
    // a. Mở kết nối SignalR tới /hubs/jobs trước khi tạo job
    await using var connection = new HubConnectionBuilder()
        .WithUrl($"{apiBaseUrl}/hubs/jobs")
        .WithAutomaticReconnect()
        .Build();

    var completionSource = new TaskCompletionSource<JobStatusMessage>(
        TaskCreationOptions.RunContinuationsAsynchronously);

    connection.On<JobStatusMessage>("JobStatusChanged", message =>
    {
        Console.WriteLine($"[SignalR] JobId: {message.JobId}, Status: {message.Status}, UpdatedAt: {message.UpdatedAt:HH:mm:ss}");

        if (message.Status == "Failed")
        {
            Console.WriteLine($"[Cảnh báo] Job {message.JobId} thất bại (Failed)!");
            completionSource.TrySetResult(message);
        }
        else if (message.Status == "Completed")
        {
            completionSource.TrySetResult(message);
        }
    });

    await connection.StartAsync();
    Console.WriteLine("Da ket noi SignalR.");

    // b. Tạo file và job bằng REST, luôn kiểm tra StatusCode trước khi đọc body
    Console.WriteLine("\n1. Gửi POST /files (đăng ký tệp mẫu):");
    var newFile = new CreateFileRequest(
        "report_2026.docx",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        1048576);

    var createFileResponse = await httpClient.PostAsJsonAsync("/files", newFile);
    if (createFileResponse.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(createFileResponse);
        return;
    }

    var fileDto = await createFileResponse.Content.ReadFromJsonAsync<FileDto>();
    Console.WriteLine($"   201 Created -> FileId: {fileDto!.Id}, FileName: {fileDto.FileName}, Size: {fileDto.Size} bytes");

    Console.WriteLine("\n2. Gửi POST /jobs (tạo job Thumbnail):");
    var createJobResponse = await httpClient.PostAsJsonAsync("/jobs", new CreateJobRequest(fileDto.Id, "Thumbnail"));
    if (createJobResponse.StatusCode != HttpStatusCode.Created)
    {
        await PrintApiErrorAsync(createJobResponse);
        return;
    }

    var jobDto = await createJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   Da tao job -> JobId: {jobDto!.Id}, Status ban dau: {jobDto.Status}");

    // c. Đăng ký theo dõi đúng job vừa tạo qua SignalR
    Console.WriteLine($"\n3. Gọi WatchJob({jobDto.Id}) trên hub:");
    await connection.InvokeAsync("WatchJob", jobDto.Id.ToString());
    Console.WriteLine($"   Đã đăng ký theo dõi nhóm job:{jobDto.Id}");

    // d. Chờ thông báo thời gian thực tối đa 10 giây
    Console.WriteLine("\n4. Đang chờ thông báo trạng thái từ SignalR (tối đa 10 giây)...");
    var timeoutTask = Task.Delay(TimeSpan.FromSeconds(10));
    var finishedTask = await Task.WhenAny(completionSource.Task, timeoutTask);
    if (finishedTask == timeoutTask)
    {
        Console.WriteLine("   Hết thời gian chờ thông báo SignalR (10 giây).");
    }

    // e. Đọc lại trạng thái cuối bằng REST (cách lấy trạng thái nếu lỡ thông báo)
    Console.WriteLine($"\n5. Gửi GET /jobs/{jobDto.Id} (đọc lại trạng thái cuối bằng REST):");
    var getJobResponse = await httpClient.GetAsync($"/jobs/{jobDto.Id}");
    if (!getJobResponse.IsSuccessStatusCode)
    {
        await PrintApiErrorAsync(getJobResponse);
        return;
    }

    var finalJob = await getJobResponse.Content.ReadFromJsonAsync<JobDto>();
    Console.WriteLine($"   200 OK -> JobId: {finalJob!.Id}, Status cuoi: {finalJob.Status}, ResultPath: {finalJob.ResultPath}");
}
catch (HttpRequestException ex)
{
    Console.WriteLine($"Lỗi kết nối tới API ({apiBaseUrl}): {ex.Message}");
    Console.WriteLine("Vui lòng kiểm tra xem FileProcessing.Api đã được khởi chạy chưa.");
}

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
record JobStatusMessage(Guid JobId, string Status, DateTimeOffset UpdatedAt);
