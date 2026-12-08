using System.Globalization;
using HotelBooking.Api;
using HotelBooking.Api.Internal;
using HotelBooking.Notifications;
using HotelBooking.Notifications.Internal;
using HotelBooking.Payments;
using HotelBooking.Payments.Internal;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using HotelBooking.Rooms.Internal;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StackExchange.Redis;

if (args.Contains("--demo"))
{
    RunDemo();
}
else if (args.Contains("--race"))
{
    RunRace();
}
else
{
    await RunApiAsync(args);
}

void RunDemo()
{
    var rooms = CreateRooms();
    var store = new InMemoryReservationStore();
    var email = new EmailNotificationSender();
    var service = new BookingService(rooms, store, email);
    var r7 = rooms[0];
    var r8 = rooms[1];
    var maya = new Guest("Maya", "maya@example.com");
    var omar = new Guest("Omar", "omar@example.com");
    var nora = new Guest("Nora", "nora@example.com");

    Console.WriteLine($"Free rooms 12-14 Nov: {Names(service.FindFreeRooms(Nov(12, 14)))}");
    Console.WriteLine($"Maya books R7 12-14 Nov: {service.Reserve(maya, r7, Nov(12, 14))}");
    Console.WriteLine($"Omar books R7 13-15 Nov: {service.Reserve(omar, r7, Nov(13, 15))}");
    Console.WriteLine($"Nora books R7 14-16 Nov: {service.Reserve(nora, r7, Nov(14, 16))}");
    Console.WriteLine($"Omar books R8 15-15 Nov: {service.Reserve(omar, r8, Nov(15, 15))}");
    Console.WriteLine($"Free rooms 12-14 Nov: {Names(service.FindFreeRooms(Nov(12, 14)))}");
    Console.WriteLine($"Maya cancels R101: {service.Cancel("R101")}");
    Console.WriteLine($"Free rooms 12-14 Nov: {Names(service.FindFreeRooms(Nov(12, 14)))}");
    Console.WriteLine($"Confirmation emails sent: {email.Sent}");
}

void RunRace()
{
    var rooms = CreateRooms();
    var r7 = rooms[0];
    var maya = new Guest("Maya", "maya@example.com");
    var omar = new Guest("Omar", "omar@example.com");
    var store = new InMemoryReservationStore();
    var service = new BookingService(rooms, store, new EmailNotificationSender(), slowStepMs: 500);
    var stay = Nov(12, 14);
    BookingResult? mayaResult = null;
    BookingResult? omarResult = null;

    Console.WriteLine("Maya and Omar both book R7 for 12-14 Nov at the same moment...");
    var mayaRequest = new Thread(() => mayaResult = service.Reserve(maya, r7, stay));
    var omarRequest = new Thread(() => omarResult = service.Reserve(omar, r7, stay));
    mayaRequest.Start();
    Thread.Sleep(100);
    omarRequest.Start();
    mayaRequest.Join();
    omarRequest.Join();

    Console.WriteLine($"Maya: {mayaResult}");
    Console.WriteLine($"Omar: {omarResult}");
    var confirmed = store.CountConfirmed(r7, stay);
    Console.WriteLine($"Confirmed reservations for R7 on 12-14 Nov: {confirmed}");
    Console.WriteLine(confirmed > 1
        ? "Double booking! Both requests checked before either one saved."
        : "Only one guest has R7.");
}

DateRange Nov(int checkIn, int checkOut) =>
    new(new DateOnly(2026, 11, checkIn), new DateOnly(2026, 11, checkOut));

string Names(IEnumerable<Room> rooms) => string.Join(", ", rooms.Select(room => room.Number));

IReadOnlyList<Room> CreateRooms() =>
    new InMemoryRoomCatalog(
    [
        new("R7", "Standard"),
        new("R8", "Deluxe")
    ]).All();

async Task RunApiAsync(string[] commandLineArgs)
{
    var portValue = Environment.GetEnvironmentVariable("HOTEL_DB_PORT") ?? "5432";
    if (!int.TryParse(portValue, out var databasePort) || databasePort is < 1 or > 65535)
    {
        throw new InvalidOperationException("HOTEL_DB_PORT must be a valid TCP port.");
    }

    var connectionString = Environment.GetEnvironmentVariable("HOTEL_DB_CONNECTION")
        ?? $"Host=localhost;Port={databasePort};Database=hotel;Username=hotel;Password=hotel";
    var backgroundConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
    {
        Pooling = false,
        Timeout = 2,
        CommandTimeout = 2
    }.ConnectionString;
    var replicaPortValue = Environment.GetEnvironmentVariable("HOTEL_REPLICA_PORT") ?? "5433";
    if (!int.TryParse(replicaPortValue, out var replicaPort) || replicaPort is < 1 or > 65535)
    {
        throw new InvalidOperationException("HOTEL_REPLICA_PORT must be a valid TCP port.");
    }

    var replicaConnectionString = Environment.GetEnvironmentVariable("HOTEL_REPLICA_CONNECTION")
        ?? $"Host=localhost;Port={replicaPort};Database=hotel;Username=hotel;Password=hotel";
    var paymentsPortValue = Environment.GetEnvironmentVariable("HOTEL_PAYMENTS_PORT") ?? "5434";
    if (!int.TryParse(paymentsPortValue, out var paymentsPort) || paymentsPort is < 1 or > 65535)
    {
        throw new InvalidOperationException("HOTEL_PAYMENTS_PORT must be a valid TCP port.");
    }

    var paymentsConnectionString = Environment.GetEnvironmentVariable("HOTEL_PAYMENTS_CONNECTION")
        ?? $"Host=localhost;Port={paymentsPort};Database=payments;Username=hotel;Password=hotel";
    var crashAfterChargeOnce = Environment.GetEnvironmentVariable("HOTEL_CRASH_AFTER_CHARGE") == "1";
    var readYourWritesSecondsValue = Environment.GetEnvironmentVariable("HOTEL_READ_YOUR_WRITES_SECONDS") ?? "5";
    if (!double.TryParse(readYourWritesSecondsValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var readYourWritesSeconds) ||
        !double.IsFinite(readYourWritesSeconds) ||
        readYourWritesSeconds is < 0 or > 3600)
    {
        throw new InvalidOperationException("HOTEL_READ_YOUR_WRITES_SECONDS must be a number from 0 to 3600.");
    }
    var redisConnectionString = Environment.GetEnvironmentVariable("HOTEL_REDIS_CONNECTION") ?? "localhost:6379";
    var brokerConnectionString = Environment.GetEnvironmentVariable("HOTEL_BROKER_CONNECTION") ?? "localhost:6380";
    var cacheEnabledValue = Environment.GetEnvironmentVariable("HOTEL_AVAILABILITY_CACHE_ENABLED") ?? "true";
    if (!bool.TryParse(cacheEnabledValue, out var cacheEnabled))
    {
        throw new InvalidOperationException("HOTEL_AVAILABILITY_CACHE_ENABLED must be true or false.");
    }

    var slowStepValue = Environment.GetEnvironmentVariable("HOTEL_SLOW_STEP") ?? "0";
    if (!int.TryParse(slowStepValue, out var slowStepMs) || slowStepMs < 0)
    {
        throw new InvalidOperationException("HOTEL_SLOW_STEP must be a non-negative integer.");
    }

    var emailSecondsValue = Environment.GetEnvironmentVariable("HOTEL_EMAIL_SECONDS") ?? "0";
    if (!double.TryParse(emailSecondsValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var emailSeconds) ||
        !double.IsFinite(emailSeconds) ||
        emailSeconds is < 0 or > 60)
    {
        throw new InvalidOperationException("HOTEL_EMAIL_SECONDS must be a number from 0 to 60.");
    }

    var crashBeforeMarkOnce = Environment.GetEnvironmentVariable("HOTEL_CRASH_BEFORE_MARK") == "1";
    var bookingWorkflow = Environment.GetEnvironmentVariable("HOTEL_BOOKING_WORKFLOW") ?? "saga";
    if (bookingWorkflow is not ("saga" or "two-phase"))
    {
        throw new InvalidOperationException("HOTEL_BOOKING_WORKFLOW must be 'saga' or 'two-phase'.");
    }

    var nodeId = Environment.GetEnvironmentVariable("HOTEL_NODE_ID") ?? "hotel";
    if (string.IsNullOrWhiteSpace(nodeId) || nodeId.Length > 64)
    {
        throw new InvalidOperationException("HOTEL_NODE_ID must contain 1 to 64 characters.");
    }

    var appPortValue = Environment.GetEnvironmentVariable("HOTEL_PORT") ?? "5080";
    if (!int.TryParse(appPortValue, out var appPort) || appPort is < 1 or > 65535)
    {
        throw new InvalidOperationException("HOTEL_PORT must be a valid TCP port.");
    }

    var builder = WebApplication.CreateBuilder(commandLineArgs);
    builder.Services.AddDbContext<RoomsDbContext>(options => options.UseNpgsql(connectionString));
    builder.Services.AddDbContext<ReservationsDbContext>(options => options.UseNpgsql(connectionString));
    builder.Services.AddSingleton<IConnectionMultiplexer>(
        _ => ConnectionMultiplexer.Connect(redisConnectionString));
    builder.Services.AddSingleton<AvailabilityStats>();
    builder.Services.AddSingleton<NotificationQueueStats>();
    builder.Services.AddSingleton(new ReadYourWritesPolicy(
        TimeProvider.System,
        TimeSpan.FromSeconds(readYourWritesSeconds)));
    builder.Services.AddSingleton<IAvailabilityCache>(services => new RedisAvailabilityCache(
        services.GetRequiredService<IConnectionMultiplexer>().GetDatabase(),
        services.GetRequiredService<AvailabilityStats>(),
        cacheEnabled));
    builder.Services.AddScoped<IRoomCatalog, PostgresRoomCatalog>();
    builder.Services.AddScoped<PostgresReservationStore>();
    builder.Services.AddScoped<IReservationStore>(services => new CountingReservationStore(
        services.GetRequiredService<PostgresReservationStore>(),
        services.GetRequiredService<AvailabilityStats>()));
    builder.Services.AddSingleton<IDecisionLog>(services => new PostgresDecisionLog(
        connectionString,
        services.GetRequiredService<ILogger<PostgresDecisionLog>>()));
    builder.Services.AddScoped<PostgresBookingCoordinator>(services => new PostgresBookingCoordinator(
        connectionString,
        paymentsConnectionString,
        services.GetRequiredService<IDecisionLog>(),
        services.GetRequiredService<ILogger<PostgresBookingCoordinator>>(),
        slowStepMs));
    builder.Services.AddSingleton<ICardCompany>(services => new PostgresCardCompany(
        paymentsConnectionString,
        services.GetRequiredService<ILogger<PostgresCardCompany>>()));
    builder.Services.AddSingleton<PostgresBookingSagaCoordinator>(services => new PostgresBookingSagaCoordinator(
        connectionString,
        services.GetRequiredService<ICardCompany>(),
        services.GetRequiredService<ILogger<PostgresBookingSagaCoordinator>>(),
        crashAfterChargeOnce,
        slowStepMs));
    builder.Services.AddHostedService<PostgresBookingSagaRecoveryWorker>();
    builder.Services.AddSingleton(services => new PostgresPreparedTransactionRecovery(
        connectionString,
        paymentsConnectionString,
        services.GetRequiredService<ILogger<PostgresPreparedTransactionRecovery>>()));
    builder.Services.AddHostedService<PreparedTransactionRecoveryWorker>();
    builder.Services.AddSingleton<IReservationReader>(
        services => new PostgresReservationReader(
            connectionString,
            replicaConnectionString,
            services.GetRequiredService<AvailabilityStats>()));
    builder.Services.AddScoped<ISpecialRequestStore>(
        _ => new PostgresSpecialRequestStore(connectionString, nodeId));
    builder.Services.AddSingleton<EmailNotificationSender>(_ => new EmailNotificationSender(emailSeconds));
    builder.Services.AddSingleton<INotificationSender>(services =>
        services.GetRequiredService<EmailNotificationSender>());
    builder.Services.AddSingleton<IRedisStreamBroker>(_ => new RedisStreamBroker(brokerConnectionString));
    builder.Services.AddSingleton<IOutboxStore>(_ => new PostgresOutboxStore(backgroundConnectionString));
    builder.Services.AddSingleton<OutboxRelay>(services => new OutboxRelay(
        services.GetRequiredService<IOutboxStore>(),
        services.GetRequiredService<IRedisStreamBroker>()));
    builder.Services.AddHostedService(services => new PostgresOutboxRelayWorker(
        services.GetRequiredService<OutboxRelay>(),
        services.GetRequiredService<IRedisStreamBroker>(),
        services.GetRequiredService<ILogger<PostgresOutboxRelayWorker>>(),
        crashBeforeMarkOnce));
    builder.Services.AddSingleton<PostgresEmailService>(services => new PostgresEmailService(
        backgroundConnectionString,
        services.GetRequiredService<IRedisStreamBroker>(),
        services.GetRequiredService<INotificationSender>()));
    builder.Services.AddHostedService<PostgresEmailServiceWorker>();
    builder.Services.AddScoped<IBookingRequestScope>(services => new BookingRequestScope(
        services.GetRequiredService<IRoomCatalog>(),
        services.GetRequiredService<IReservationStore>(),
        services.GetRequiredService<INotificationSender>(),
        services.GetRequiredService<PostgresBookingCoordinator>(),
        services.GetRequiredService<PostgresBookingSagaCoordinator>(),
        bookingWorkflow,
        slowStepMs));

    var app = builder.Build();
    var contract = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.yaml"));
    HotelApi.Map(app, app.Services.GetRequiredService<IServiceScopeFactory>(), contract);
    await app.RunAsync($"http://localhost:{appPort}");
}

public partial class Program { }
