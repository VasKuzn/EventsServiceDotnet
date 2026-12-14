[CmdletBinding()]
param(
    [string] $UsersUrl = 'http://localhost:5101',
    [string] $EventsUrl = 'http://localhost:5102',
    [string] $BookingsUrl = 'http://localhost:5103',
    [ValidateRange(1, 300)]
    [int] $TimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
$UsersUrl = $UsersUrl.TrimEnd('/')
$EventsUrl = $EventsUrl.TrimEnd('/')
$BookingsUrl = $BookingsUrl.TrimEnd('/')

function Wait-ApiReady([string] $Uri) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        try {
            Invoke-RestMethod -Uri $Uri -TimeoutSec 3 | Out-Null
            return
        } catch {
            Start-Sleep -Milliseconds 500
        }
    }

    throw "API did not become ready at $Uri."
}

function Register-AndLogin([string] $Role) {
    $login = "smoke-$($Role.ToLowerInvariant())-$([Guid]::NewGuid().ToString('N'))"
    $password = [Guid]::NewGuid().ToString('N')
    $register = @{ login = $login; password = $password; role = $Role } | ConvertTo-Json -Compress
    Invoke-RestMethod -Uri "$UsersUrl/auth/register" -Method Post -ContentType 'application/json' -Body $register -TimeoutSec 5 | Out-Null

    $credentials = @{ login = $login; password = $password } | ConvertTo-Json -Compress
    $session = Invoke-RestMethod -Uri "$UsersUrl/auth/login" -Method Post -ContentType 'application/json' -Body $credentials -TimeoutSec 5
    if ([string]::IsNullOrWhiteSpace($session.token)) {
        throw "UsersService did not issue a JWT for role $Role."
    }

    return @{ Authorization = "Bearer $($session.token)" }
}

function Assert-HttpStatus([int] $Expected, [hashtable] $Request) {
    try {
        $status = [int](Invoke-WebRequest @Request -UseBasicParsing -TimeoutSec 5).StatusCode
    } catch {
        if ($null -eq $_.Exception.Response) { throw }
        $status = [int]$_.Exception.Response.StatusCode
    }

    if ($status -ne $Expected) {
        throw "Expected HTTP $Expected for $($Request.Method) $($Request.Uri), got $status."
    }
}

Wait-ApiReady "$UsersUrl/health"
Wait-ApiReady "$EventsUrl/health"
Wait-ApiReady "$BookingsUrl/health"

$adminHeaders = Register-AndLogin 'Admin'
$userHeaders = Register-AndLogin 'User'

$startAt = [DateTime]::UtcNow.AddDays(1)
$eventInput = @{
    title = 'Kafka smoke test'
    startAt = $startAt.ToString('o')
    endAt = $startAt.AddHours(1).ToString('o')
    totalSeats = 2
} | ConvertTo-Json -Compress
Assert-HttpStatus 403 @{
    Uri = "$EventsUrl/events"; Method = 'Post'; Headers = $userHeaders
    ContentType = 'application/json'; Body = $eventInput
}
$event = Invoke-RestMethod -Uri "$EventsUrl/events" -Method Post -Headers $adminHeaders -ContentType 'application/json' -Body $eventInput -TimeoutSec 5
$eventUri = "$EventsUrl/events/$($event.id)"
Assert-HttpStatus 403 @{
    Uri = $eventUri; Method = 'Put'; Headers = $userHeaders
    ContentType = 'application/json'; Body = $eventInput
}
Assert-HttpStatus 403 @{ Uri = $eventUri; Method = 'Delete'; Headers = $userHeaders }
$before = (Invoke-RestMethod -Uri $eventUri -TimeoutSec 5).availableSeats
if ($before -ne 2) { throw "Expected two available seats before booking, got $before." }

$bookUri = "$BookingsUrl/events/$($event.id)/book"
Assert-HttpStatus 401 @{ Uri = $bookUri; Method = 'Post' }
$booking = Invoke-RestMethod -Uri $bookUri -Method Post -Headers $userHeaders -TimeoutSec 5
$bookingUri = "$BookingsUrl/bookings/$($booking.id)"
Assert-HttpStatus 401 @{ Uri = $bookingUri; Method = 'Get' }
Assert-HttpStatus 401 @{ Uri = $bookingUri; Method = 'Delete' }
$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
do {
    $bookingState = Invoke-RestMethod -Uri $bookingUri -Headers $userHeaders -TimeoutSec 5
    $after = (Invoke-RestMethod -Uri $eventUri -TimeoutSec 5).availableSeats
    if ($bookingState.status -eq 'Confirmed' -and $after -eq ($before - 1)) {
        [pscustomobject]@{
            EventId = $event.id
            BookingId = $booking.id
            BookingStatus = $bookingState.status
            SeatsBefore = $before
            SeatsAfter = $after
            UnauthorizedBookingHttpStatus = 401
            NonAdminEventWriteHttpStatus = 403
        }
        return
    }

    Start-Sleep -Milliseconds 500
} while ([DateTime]::UtcNow -lt $deadline)

throw "Booking $($booking.id) has status $($bookingState.status) and $after available seats after waiting for Kafka."
