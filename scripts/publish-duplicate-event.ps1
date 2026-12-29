param(
    [string]$JobId = ([Guid]::NewGuid().ToString()),
    [string]$UserName = "guest",
    [string]$Password = "guest",
    [string]$ManagementUrl = "http://localhost:15672"
)

$eventId = [Guid]::NewGuid().ToString()
$eventPayload = @{
    EventId = $eventId
    EventType = "job.completed"
    JobId = $JobId
    Status = "Completed"
    ResultPath = "simulated/$JobId"
    ErrorMessage = $null
    Version = "1.0"
    OccurredAt = (Get-Date).ToString("O")
} | ConvertTo-Json -Compress

$publishBody = @{
    properties = @{
        content_type = "application/json"
        message_id = $eventId
        type = "job.completed"
        delivery_mode = 2
    }
    routing_key = "job.completed"
    payload = $eventPayload
    payload_encoding = "string"
} | ConvertTo-Json -Depth 5

$pair = "${UserName}:${Password}"
$encodedCreds = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($pair))
$headers = @{
    Authorization = "Basic $encodedCreds"
}

$endpoint = "$($ManagementUrl.TrimEnd('/'))/api/exchanges/%2f/fileprocessing.events/publish"

Write-Host "Publishing duplicate event EventId=$eventId for JobId=$JobId..."

for ($i = 1; $i -le 2; $i++) {
    $res = Invoke-RestMethod -Method Post -Uri $endpoint -Headers $headers -ContentType "application/json" -Body $publishBody
    Write-Host "[$i/2] routed=$($res.routed)"
}
