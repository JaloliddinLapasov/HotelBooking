param(
    [string]$BaseUrl = 'http://localhost:5080',
    [ValidateRange(1, 200)]
    [int]$Count = 30
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$client = [System.Net.Http.HttpClient]::new()
$client.BaseAddress = [Uri]($BaseUrl.TrimEnd('/') + '/')
$requests = [System.Collections.Generic.List[System.Net.Http.HttpRequestMessage]]::new()
$tasks = [System.Collections.Generic.List[System.Threading.Tasks.Task[System.Net.Http.HttpResponseMessage]]]::new()
$startDay = [DateTime]::new(2040, 1, 1).AddDays((Get-Random -Minimum 0 -Maximum 20000))

for ($index = 0; $index -lt $Count; $index++) {
    $checkIn = $startDay.AddDays($index * 2).ToString('yyyy-MM-dd')
    $checkOut = $startDay.AddDays($index * 2 + 2).ToString('yyyy-MM-dd')
    $room = if (($index % 2) -eq 0) { 'R7' } else { 'R8' }
    $guestNumber = [int][Math]::Floor($index / 2) + 1
    $body = @{
        guestName = "Burst guest $index"
        guestEmail = "guest${guestNumber}${room}@example.com"
        room = $room
        checkIn = $checkIn
        checkOut = $checkOut
    } | ConvertTo-Json -Compress

    $request = [System.Net.Http.HttpRequestMessage]::new(
        [System.Net.Http.HttpMethod]::Post,
        'reservations')
    $request.Content = [System.Net.Http.StringContent]::new(
        $body,
        [System.Text.Encoding]::UTF8,
        'application/json')
    $requests.Add($request)
    $tasks.Add($client.SendAsync($request))
}

$responses = [System.Threading.Tasks.Task]::WhenAll($tasks.ToArray()).GetAwaiter().GetResult()
$statusCounts = $responses |
    Group-Object { [int]$_.StatusCode } |
    ForEach-Object { [PSCustomObject]@{ Status = $_.Name; Count = $_.Count } }
$stats = $client.GetStringAsync('stats').GetAwaiter().GetResult() | ConvertFrom-Json

[PSCustomObject]@{
    Requested = $Count
    Statuses = @($statusCounts)
    Stats = $stats
} | ConvertTo-Json -Depth 4

foreach ($response in $responses) { $response.Dispose() }
foreach ($request in $requests) { $request.Dispose() }
$client.Dispose()
