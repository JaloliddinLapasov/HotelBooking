param(
    [ValidateRange(1, 1000000)]
    [int]$Rows = 200000,
    [ValidateRange(1, 4096)]
    [int]$PayloadBytes = 100,
    [ValidateRange(1, 10)]
    [int]$Bursts = 3
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$composeFile = Join-Path $repositoryRoot 'docker-compose.yml'

function Invoke-DatabaseSql {
    param(
        [string]$Service,
        [string]$Database,
        [string]$Sql
    )

    $result = & docker compose -f $composeFile exec -T $Service `
        psql -X -A -t -v ON_ERROR_STOP=1 -U hotel -d $Database -c $Sql
    if ($LASTEXITCODE -ne 0) {
        throw "The SQL probe failed on Compose service '$Service'."
    }

    return ($result -join '').Trim()
}

function Invoke-DatabaseScript {
    param([string]$Sql)

    $result = $Sql | & docker compose -f $composeFile exec -T db `
        psql -X -A -t -q -v ON_ERROR_STOP=1 -U hotel -d hotel -f -
    if ($LASTEXITCODE -ne 0) {
        throw 'The lag burst SQL failed on the primary.'
    }

    return @($result | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

function Get-PrimaryLagSample {
    param([string]$Label)

    Invoke-DatabaseSql -Service 'db' -Database 'hotel' -Sql @"
SELECT '$Label|' ||
       COALESCE(replay_lag::text, 'NULL') || '|' ||
       COALESCE(pg_wal_lsn_diff(pg_current_wal_lsn(), replay_lsn)::bigint::text, '0')
FROM pg_stat_replication
LIMIT 1
"@
}

$samples = [System.Collections.Generic.List[object]]::new()
$created = $false

try {
    $quiet = Get-PrimaryLagSample -Label 'quiet'
    $samples.Add([PSCustomObject]@{ Sample = $quiet })

    Invoke-DatabaseSql -Service 'db' -Database 'hotel' -Sql @'
CREATE TABLE lag_test (
    batch_id integer NOT NULL,
    id integer NOT NULL,
    note text NOT NULL,
    PRIMARY KEY (batch_id, id)
)
'@ | Out-Null
    $created = $true

    for ($burst = 1; $burst -le $Bursts; $burst++) {
        $insertAndSample = @"
INSERT INTO lag_test (batch_id, id, note)
SELECT $burst, row_id, repeat('x', $PayloadBytes)
FROM generate_series(1, $Rows) AS row_id;
SELECT 'burst-$burst|' ||
       COALESCE(replay_lag::text, 'NULL') || '|' ||
       COALESCE(pg_wal_lsn_diff(pg_current_wal_lsn(), replay_lsn)::bigint::text, '0')
FROM pg_stat_replication
LIMIT 1;
"@
        $immediate = Invoke-DatabaseScript -Sql $insertAndSample
        $replicatedRows = 0
$visibilityWatch = [System.Diagnostics.Stopwatch]::StartNew()
while ($replicatedRows -lt $Rows -and $visibilityWatch.Elapsed.TotalSeconds -lt 60) {
            $replicatedRows = [int](Invoke-DatabaseSql -Service 'replica' -Database 'hotel' -Sql `
                "SELECT count(*) FROM lag_test WHERE batch_id = $burst")
            if ($replicatedRows -lt $Rows) {
                Start-Sleep -Milliseconds 20
            }
        }
        $watch.Stop()
        if ($replicatedRows -ne $Rows) {
            throw "Replica did not replay burst $burst within 60 seconds."
        }
        $visibilityWatch.Stop()
        $visibleMilliseconds = $visibilityWatch.ElapsedMilliseconds
        if ($visibleMilliseconds -lt 1000) {
            Start-Sleep -Milliseconds (1000 - $visibleMilliseconds)
        }
        $afterOneSecond = Get-PrimaryLagSample -Label "burst-$burst-after-1s"

        $samples.Add([PSCustomObject]@{
            Sample = $immediate | Where-Object { $_ -like "burst-$burst|*" } | Select-Object -First 1
        })
        $samples.Add([PSCustomObject]@{
            Sample = $afterOneSecond
            RowsVisibleAfterOneSecond = $replicatedRows
            Rows = $replicatedRows
            TimeToLastRowMilliseconds = $visibleMilliseconds
        })
    }

    [PSCustomObject]@{
        RowsPerBurst = $Rows
        PayloadBytes = $PayloadBytes
        Bursts = $samples
    } | ConvertTo-Json -Depth 4
}
finally {
    if ($created) {
        Invoke-DatabaseSql -Service 'db' -Database 'hotel' -Sql 'DROP TABLE lag_test' | Out-Null
    }
}
