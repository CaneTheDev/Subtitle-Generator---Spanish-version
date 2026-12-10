# Test Gemini model availability
param(
    [Parameter(Mandatory=$false)]
    [string]$ApiKey,
    
    [Parameter(Mandatory=$false)]
    [string]$EnvFile = ".env"
)

# Try to load API key from .env file
$apiKeys = @()
if (Test-Path $EnvFile) {
    Write-Host "Loading API keys from $EnvFile..." -ForegroundColor Gray
    Get-Content $EnvFile | ForEach-Object {
        $line = $_.Trim()
        if ($line -match '^(GOOGLE_API_KEY|GEMINI_API_KEY)(_\d+)?=(.+)$') {
            $key = $matches[3].Trim().Trim('"').Trim("'")
            if (-not [string]::IsNullOrWhiteSpace($key) -and $key -notlike '#*') {
                $apiKeys += $key
            }
        }
    }
}

# Use provided API key or first from .env
if (-not [string]::IsNullOrWhiteSpace($ApiKey)) {
    $testKey = $ApiKey
} elseif ($apiKeys.Count -gt 0) {
    $testKey = $apiKeys[0]
    Write-Host "Found $($apiKeys.Count) API key(s) in .env file" -ForegroundColor Gray
    Write-Host "Using first key for testing" -ForegroundColor Gray
} else {
    Write-Host "No API keys found in $EnvFile" -ForegroundColor Red
    $testKey = Read-Host -Prompt "Enter your Gemini API key"
}

$models = @(
    # High-volume lite models
    "gemini-3.5-flash-lite",
    "gemini-3.1-flash-lite",
    "gemini-2.5-flash-lite",
    
    # Latest/experimental models
    "gemini-4-hydrogen",
    "gemini-3.8-flash",
    "gemini-3.6-flash",
    "gemini-3.5-flash",
    "gemini-2.0-flash-exp",
    
    # Stable versioned models
    "gemini-2.5-flash",
    "gemini-1.5-flash-002",
    "gemini-1.5-flash-001",
    "gemini-1.5-flash",
    "gemini-1.5-pro-002",
    "gemini-1.5-pro-001",
    "gemini-1.5-pro",
    
    # Latest aliases
    "gemini-flash-latest",
    "gemini-pro-latest"
)

$testPrompt = @{
    contents = @(
        @{
            parts = @(
                @{ text = "Respond with just the word 'OK' if you can read this." }
            )
        }
    )
    generationConfig = @{
        temperature = 0.2
    }
} | ConvertTo-Json -Depth 10

Write-Host "`n=== Testing Gemini Models ===" -ForegroundColor Cyan
Write-Host "Using API key: $($testKey.Substring(0, 8))..." -ForegroundColor Gray
Write-Host ""

$results = @()

foreach ($model in $models) {
    $url = "https://generativelanguage.googleapis.com/v1beta/models/${model}:generateContent?key=$testKey"
    
    Write-Host "Testing: $model" -ForegroundColor Yellow -NoNewline
    
    try {
        $response = Invoke-RestMethod -Uri $url `
            -Method Post `
            -ContentType "application/json" `
            -Body $testPrompt `
            -TimeoutSec 30 `
            -ErrorAction Stop
        
        if ($response.candidates -and $response.candidates[0].content.parts) {
            $responseText = $response.candidates[0].content.parts[0].text
            Write-Host " → ✓ SUCCESS" -ForegroundColor Green
            Write-Host "  Response: $responseText" -ForegroundColor Gray
            $results += [PSCustomObject]@{
                Model = $model
                Status = "✓ Available"
                StatusCode = 200
            }
        } else {
            Write-Host " → ⚠ UNEXPECTED RESPONSE" -ForegroundColor Yellow
            Write-Host "  $($response | ConvertTo-Json -Depth 3 -Compress)" -ForegroundColor Gray
            $results += [PSCustomObject]@{
                Model = $model
                Status = "⚠ Unexpected"
                StatusCode = 200
            }
        }
    }
    catch {
        $statusCode = $_.Exception.Response.StatusCode.value__
        $errorBody = ""
        
        if ($_.ErrorDetails.Message) {
            try {
                $errorJson = $_.ErrorDetails.Message | ConvertFrom-Json
                $errorBody = $errorJson.error.message
            }
            catch {
                $errorBody = $_.ErrorDetails.Message
            }
        }
        
        switch ($statusCode) {
            404 {
                Write-Host " → ✗ NOT FOUND (404)" -ForegroundColor Red
                Write-Host "  Model does not exist or has been retired" -ForegroundColor Gray
                $results += [PSCustomObject]@{
                    Model = $model
                    Status = "✗ Not Found"
                    StatusCode = 404
                }
            }
            403 {
                Write-Host " → ✗ FORBIDDEN (403)" -ForegroundColor Red
                Write-Host "  $errorBody" -ForegroundColor Gray
                $results += [PSCustomObject]@{
                    Model = $model
                    Status = "✗ Forbidden"
                    StatusCode = 403
                }
            }
            401 {
                Write-Host " → ✗ UNAUTHORIZED (401)" -ForegroundColor Red
                Write-Host "  Check your API key" -ForegroundColor Gray
                $results += [PSCustomObject]@{
                    Model = $model
                    Status = "✗ Unauthorized"
                    StatusCode = 401
                }
            }
            429 {
                Write-Host " → ✗ RATE LIMITED (429)" -ForegroundColor Red
                Write-Host "  $errorBody" -ForegroundColor Gray
                $results += [PSCustomObject]@{
                    Model = $model
                    Status = "✗ Rate Limited"
                    StatusCode = 429
                }
            }
            503 {
                Write-Host " → ✗ UNAVAILABLE (503)" -ForegroundColor Red
                Write-Host "  Service temporarily overloaded" -ForegroundColor Gray
                $results += [PSCustomObject]@{
                    Model = $model
                    Status = "✗ Unavailable"
                    StatusCode = 503
                }
            }
            default {
                Write-Host " → ✗ ERROR ($statusCode)" -ForegroundColor Red
                Write-Host "  $errorBody" -ForegroundColor Gray
                $results += [PSCustomObject]@{
                    Model = $model
                    Status = "✗ Error"
                    StatusCode = $statusCode
                }
            }
        }
    }
    
    Start-Sleep -Milliseconds 500
}

Write-Host "`n=== Test Complete ===" -ForegroundColor Cyan
Write-Host ""

# Summary table
Write-Host "=== Summary ===" -ForegroundColor Cyan
$results | Format-Table -AutoSize

$available = $results | Where-Object { $_.StatusCode -eq 200 }
Write-Host "Available models: $($available.Count) of $($results.Count)" -ForegroundColor $(if ($available.Count -gt 0) { "Green" } else { "Red" })

if ($available.Count -gt 0) {
    Write-Host "`nRecommended waterfall order:" -ForegroundColor Yellow
    $available | ForEach-Object { Write-Host "  - $($_.Model)" -ForegroundColor Gray }
}

Write-Host ""
