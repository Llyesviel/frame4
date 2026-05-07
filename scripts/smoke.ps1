$ErrorActionPreference = 'Stop'
$base = 'http://localhost:5080'
$H = @{ 'X-Correlation-Id' = 'cor-smoke' }

function Post-Event($processKey, $idem, $evt, $fail = $false) {
    $body = @{
        processKey = $processKey
        idempotencyKey = $idem
        event = $evt
        simulateFailure = $fail
    } | ConvertTo-Json -Compress
    Invoke-RestMethod -Method POST -Uri "$base/api/events" -Headers $H -ContentType 'application/json' -Body $body
}

Write-Host "== 5.1 Happy path =="
Post-Event 'ROOM-42' 'e1' 'Accept'      | ConvertTo-Json -Compress | Write-Host
Post-Event 'ROOM-42' 'e2' 'Book'        | ConvertTo-Json -Compress | Write-Host
Post-Event 'ROOM-42' 'e3' 'GrantAccess' | ConvertTo-Json -Compress | Write-Host
Post-Event 'ROOM-42' 'e4' 'Complete'    | ConvertTo-Json -Compress | Write-Host

Write-Host "`n== 5.2 Duplicate on ROOM-77 =="
Post-Event 'ROOM-77' 'x1' 'Accept' | ConvertTo-Json -Compress | Write-Host
Post-Event 'ROOM-77' 'x1' 'Accept' | ConvertTo-Json -Compress | Write-Host

Write-Host "`n== 5.3 Compensation on ROOM-88 =="
Post-Event 'ROOM-88' 'a' 'Accept' | Out-Null
Post-Event 'ROOM-88' 'b' 'Book'   | Out-Null
Post-Event 'ROOM-88' 'c' 'GrantAccess' $true | ConvertTo-Json -Compress | Write-Host

Write-Host "`n== 5.4 Failure without compensation on ROOM-99 =="
Post-Event 'ROOM-99' 'a' 'Accept' $true | ConvertTo-Json -Compress | Write-Host

Write-Host "`n== 5.5 Invalid transition on ROOM-55 =="
Post-Event 'ROOM-55' 'a' 'Complete' | ConvertTo-Json -Compress | Write-Host

Write-Host "`n== 5.6 Liveness =="
(Invoke-WebRequest -Uri "$base/health/live" -UseBasicParsing).Content | Write-Host

Write-Host "`n== 5.7 Readiness: healthy =="
(Invoke-WebRequest -Uri "$base/health/ready" -UseBasicParsing).Content | Write-Host

Write-Host "`n== 5.7 Readiness: degraded =="
Invoke-RestMethod -Method POST -Uri "$base/api/admin/degrade?value=true" | Out-Null
try {
    (Invoke-WebRequest -Uri "$base/health/ready" -UseBasicParsing).Content | Write-Host
} catch {
    Write-Host "STATUS: $($_.Exception.Response.StatusCode.Value__)"
    $s = $_.Exception.Response.GetResponseStream()
    (New-Object IO.StreamReader($s)).ReadToEnd() | Write-Host
}
Invoke-RestMethod -Method POST -Uri "$base/api/admin/degrade?value=false" | Out-Null

Write-Host "`n== 5.8 Metrics =="
(Invoke-WebRequest -Uri "$base/metrics" -UseBasicParsing).Content | Write-Host

Write-Host "`n== Snapshot ROOM-42 =="
(Invoke-WebRequest -Uri "$base/api/processes/ROOM-42" -UseBasicParsing).Content | Write-Host

Write-Host "`n== Snapshot ROOM-88 (compensated) =="
(Invoke-WebRequest -Uri "$base/api/processes/ROOM-88" -UseBasicParsing).Content | Write-Host
