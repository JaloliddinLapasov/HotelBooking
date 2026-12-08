param(
    [string]$FirstUrl = "http://localhost:5080",
    [string]$SecondUrl = "http://localhost:5081",
    [string]$Room = "R7"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http
$checkInDate = [DateTime]::UtcNow.Date.AddDays(90)
$checkOutDate = $checkInDate.AddDays(2)
$checkIn = $checkInDate.ToString("yyyy-MM-dd")
$checkOut = $checkOutDate.ToString("yyyy-MM-dd")
$firstBase = $FirstUrl.TrimEnd("/")
$secondBase = $SecondUrl.TrimEnd("/")
$guests = @(
    @{ Url = $firstBase; GuestName = "Maya"; GuestEmail = "maya-race@example.com" },
    @{ Url = $secondBase; GuestName = "Omar"; GuestEmail = "omar-race@example.com" }
)
$client = [System.Net.Http.HttpClient]::new()
$contents = [System.Collections.Generic.List[System.Net.Http.StringContent]]::new()
$tasks = [System.Collections.Generic.List[System.Threading.Tasks.Task[System.Net.Http.HttpResponseMessage]]]::new()

foreach ($guest in $guests) {
    $payload = @{
        guestName = $guest.GuestName
        guestEmail = $guest.GuestEmail
        room = $Room
        checkIn = $checkIn
        checkOut = $checkOut
    } | ConvertTo-Json -Compress
    $content = [System.Net.Http.StringContent]::new(
        $payload,
        [System.Text.Encoding]::UTF8,
        "application/json")
    $contents.Add($content)
    $tasks.Add($client.PostAsync("$($guest.Url)/reservations", $content))
}

[System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks.ToArray())
$createdCount = 0
$conflictCount = 0
$winner = $null

for ($index = 0; $index -lt $tasks.Count; $index++) {
    $response = $tasks[$index].Result
    $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    Write-Output "$([int]$response.StatusCode) $body"

    if ($response.StatusCode -eq [System.Net.HttpStatusCode]::Created) {
        $createdCount++
        $winner = @{
            Url = $guests[$index].Url
            Id = ($body | ConvertFrom-Json).id
        }
    }
    elseif ($response.StatusCode -eq [System.Net.HttpStatusCode]::Conflict) {
        $conflictCount++
    }
    else {
        throw "Unexpected race response: $([int]$response.StatusCode) $body"
    }

    $response.Dispose()
}

if ($createdCount -ne 1 -or $conflictCount -ne 1) {
    throw "Expected one 201 Created and one 409 Conflict; received $createdCount and $conflictCount."
}

$cleanup = $client.DeleteAsync("$($winner.Url)/reservations/$($winner.Id)").GetAwaiter().GetResult()
$null = $cleanup.EnsureSuccessStatusCode()
$cleanup.Dispose()
$contents | ForEach-Object { $_.Dispose() }
$client.Dispose()
