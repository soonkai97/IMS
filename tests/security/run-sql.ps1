# Runs the SQL from standard input with the SqlClient that is part of Windows, so the probes need neither sqlcmd nor an ODBC driver.
# Rows are printed with commas between the columns. Only for your own throw-away or development database, with Windows sign-in.
#   Get-Content rows.sql | powershell -NoProfile -ExecutionPolicy Bypass -File tests/security/run-sql.ps1 -Server '(localdb)\MSSQLLocalDB' -Database <name>
param([Parameter(Mandatory)][string]$Server, [Parameter(Mandatory)][string]$Database)
$ErrorActionPreference = 'Stop'
$sql = [Console]::In.ReadToEnd()
$connection = New-Object System.Data.SqlClient.SqlConnection "Server=$Server;Database=$Database;Integrated Security=True;TrustServerCertificate=True"
$connection.Open()
try {
  # GO is a sqlcmd word, not SQL: it separates the batches.
  foreach ($batch in ($sql -split '(?mi)^\s*GO\s*$')) {
    if ([string]::IsNullOrWhiteSpace($batch)) { continue }
    $command = $connection.CreateCommand()
    $command.CommandText = $batch
    $reader = $command.ExecuteReader()
    try {
      do {
        while ($reader.Read()) { (0..($reader.FieldCount - 1) | ForEach-Object { if ($reader.IsDBNull($_)) { 'NULL' } else { [string]$reader.GetValue($_) } }) -join ',' }
      } while ($reader.NextResult())
    } finally { $reader.Close() }
  }
} finally { $connection.Close() }
