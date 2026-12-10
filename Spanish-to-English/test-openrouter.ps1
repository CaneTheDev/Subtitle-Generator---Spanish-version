# Test OpenRouter API with Qwen model
param(
    [Parameter(Mandatory=$false)]
    [string]$ApiKey,
    
    [Parameter(Mandatory=$false)]
    [string]$Model = "qwen/qwen4-35b-a3b"
)

# Try to load API key from environment or .env file
if ([string]::IsNullOrWhiteSpace($ApiKey)) {
    # Check environment variable first
    $ApiKey = $env:OPENROUTER_API_KEY
    
    # If not in environment, try .env file
    if ([string]::IsNullOrWhiteSpace($ApiKey) -and (Test-Path ".env")) {
        Write-Host "Loading API key from .env file..." -ForegroundColor Gray
        Get-Content ".env" | ForEach-Object {
            $line = $_.Trim()
            if ($line -match '^OPENROUTER_API_KEY=(.+)$') {
                $ApiKey = $matches[1].Trim().Trim('"').Trim("'")
            }
        }
    }
    
    if ([string]::IsNullOrWhiteSpace($ApiKey)) {
        Write-Host "No API key found in environment or .env file" -ForegroundColor Red
        $ApiKey = Read-Host -Prompt "Enter your OpenRouter API key"
    }
}

Write-Host "`n=== Testing OpenRouter API ===" -ForegroundColor Cyan
Write-Host "Model: $Model" -ForegroundColor Gray
Write-Host "API Key: $($ApiKey.Substring(0, [Math]::Min(12, $ApiKey.Length)))..." -ForegroundColor Gray
Write-Host ""

# Test message
$testMessages = @(
    @{
        role = "user"
        content = "Translate these Spanish subtitle lines to English JSON. Return only the JSON array: [{`"id`":`"1`",`"text`":`"¿Qué pasa?`"},{`"id`":`"2`",`"text`":`"¡Buenos días!`"}]"
    }
)

$requestBody = @{
    model = $Model
    messages = $testMessages
} | ConvertTo-Json -Depth 10

Write-Host "Sending test request..." -ForegroundColor Yellow
$sw = [System.Diagnostics.Stopwatch]::StartNew()

try {
    $response = Invoke-RestMethod -Uri "https://openrouter.ai/api/v1/chat/completions" `
        -Method Post `
        -ContentType "application/json" `
        -Headers @{
            "Authorization" = "Bearer $ApiKey"
        } `
        -Body $requestBody `
        -TimeoutSec 60 `
        -ErrorAction Stop
    
    $sw.Stop()
    
    Write-Host "✓ SUCCESS ($($sw.Elapsed.TotalSeconds.ToString('F1'))s)" -ForegroundColor Green
    Write-Host ""
    
    if ($response.choices -and $response.choices[0].message) {
        $content = $response.choices[0].message.content
        Write-Host "Response:" -ForegroundColor Yellow
        Write-Host $content -ForegroundColor White
        Write-Host ""
        
        # Try to parse as JSON
        try {
            $json = $content | ConvertFrom-Json
            Write-Host "✓ Valid JSON response" -ForegroundColor Green
            Write-Host "Translated items: $($json.Count)" -ForegroundColor Gray
        }
        catch {
            Write-Host "⚠ Response is not valid JSON" -ForegroundColor Yellow
        }
    }
    
    # Show usage stats if available
    if ($response.usage) {
        Write-Host ""
        Write-Host "Usage Statistics:" -ForegroundColor Cyan
        Write-Host "  Prompt tokens: $($response.usage.prompt_tokens)" -ForegroundColor Gray
        Write-Host "  Completion tokens: $($response.usage.completion_tokens)" -ForegroundColor Gray
        Write-Host "  Total tokens: $($response.usage.total_tokens)" -ForegroundColor Gray
    }
    
    Write-Host ""
    Write-Host "✅ OpenRouter API is working!" -ForegroundColor Green
}
catch {
    $sw.Stop()
    Write-Host "✗ FAILED ($($sw.Elapsed.TotalSeconds.ToString('F1'))s)" -ForegroundColor Red
    Write-Host ""
    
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
    
    Write-Host "Error Details:" -ForegroundColor Red
    Write-Host "  Status Code: $statusCode" -ForegroundColor Gray
    Write-Host "  Message: $errorBody" -ForegroundColor Gray
    Write-Host ""
    
    if ($statusCode -eq 401) {
        Write-Host "⚠ Check your API key at https://openrouter.ai/keys" -ForegroundColor Yellow
    }
    elseif ($statusCode -eq 402) {
        Write-Host "⚠ Insufficient credits. Add credits at https://openrouter.ai/credits" -ForegroundColor Yellow
    }
    elseif ($statusCode -eq 429) {
        Write-Host "⚠ Rate limit exceeded. Wait and try again." -ForegroundColor Yellow
    }
}

Write-Host ""
