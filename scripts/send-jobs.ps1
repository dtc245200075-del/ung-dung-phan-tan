param(
    [int]$N = 5,
    [string]$ApiUrl = "http://localhost:5000",
    [string]$ProcessingType = "Thumbnail"
)

$baseUrl = $ApiUrl.TrimEnd('/')

$fileBody = @{
    fileName = "batch_sample.png"
    contentType = "image/png"
    size = 524288
} | ConvertTo-Json

$file = Invoke-RestMethod -Method Post -Uri "$baseUrl/files" -ContentType "application/json" -Body $fileBody
Write-Host "Registered FileId: $($file.id) ($($file.fileName))"

for ($i = 1; $i -le $N; $i++) {
    $jobBody = @{
        fileId = $file.id
        processingType = $ProcessingType
    } | ConvertTo-Json

    $job = Invoke-RestMethod -Method Post -Uri "$baseUrl/jobs" -ContentType "application/json" -Body $jobBody
    Write-Host "[$i/$N] jobId=$($job.id) status=$($job.status)"
}
