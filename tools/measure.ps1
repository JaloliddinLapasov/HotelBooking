param(
    [string]$BaseUrl = "http://localhost:5080",
    [int]$SearchCount = 1000,
    [string]$CheckIn = "2026-11-12",
    [string]$CheckOut = "2026-11-14"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http
if ($SearchCount -lt 1) {
    throw "SearchCount must be greater than zero."
}
try {
    $checkInDate = [DateTime]::ParseExact(
        $CheckIn,
        "yyyy-MM-dd",
        [Globalization.CultureInfo]::InvariantCulture)
    $checkOutDate = [DateTime]::ParseExact(
        $CheckOut,
        "yyyy-MM-dd",
        [Globalization.CultureInfo]::InvariantCulture)
}
catch {
    throw "CheckIn and CheckOut must use YYYY-MM-DD dates."
}
if ($checkOutDate -le $checkInDate) {
    throw "CheckOut must be after CheckIn."
}

$client = [System.Net.Http.HttpClient]::new()
$client.BaseAddress = [Uri]::new($BaseUrl.TrimEnd("/") + "/")
$statsPath = "stats"
$searchPath = "rooms/availability?checkIn=$CheckIn&checkOut=$CheckOut"
$beforeResponse = $client.GetAsync($statsPath).GetAwaiter().GetResult()
$null = $beforeResponse.EnsureSuccessStatusCode()
$before = $beforeResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
$times = [double[]]::new($SearchCount)

for ($index = 0; $index -lt $SearchCount; $index++) {
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $response = $client.GetAsync($searchPath).GetAwaiter().GetResult()
    $timer.Stop()
    $null = $response.EnsureSuccessStatusCode()
    $times[$index] = $timer.Elapsed.TotalMilliseconds
    $response.Dispose()
}

$afterResponse = $client.GetAsync($statsPath).GetAwaiter().GetResult()
$null = $afterResponse.EnsureSuccessStatusCode()
$after = $afterResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
$client.Dispose()

$sorted = @($times | Sort-Object)
$p95Index = [Math]::Max(0, [Math]::Ceiling($SearchCount * 0.95) - 1)
$average = ($times | Measure-Object -Average).Average

[PSCustomObject]@{
    Searches = $SearchCount
    AverageMs = [Math]::Round($average, 3)
    P95Ms = [Math]::Round($sorted[$p95Index], 3)
    DatabaseQueries = [long]$after.databaseQueries - [long]$before.databaseQueries
    CacheHits = [long]$after.cacheHits - [long]$before.cacheHits
    CacheMisses = [long]$after.cacheMisses - [long]$before.cacheMisses
}
