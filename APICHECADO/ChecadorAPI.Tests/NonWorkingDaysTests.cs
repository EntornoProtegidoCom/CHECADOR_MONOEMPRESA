using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text.Json;
using ChecadorAPI.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Moq.Protected;
using Xunit;

namespace ChecadorAPI.Tests;

public sealed class NonWorkingDaysTests
{
    [Fact]
    public async Task ReturnsInclusiveHolidayAndVacationDataForRequestedWorker()
    {
        var holidays = CreateHolidays();
        holidays.Rows.Add(11, new DateTime(2026, 1, 1), "Año Nuevo", true);
        holidays.Rows.Add(12, new DateTime(2027, 12, 31), "Festivo local", false);
        var vacations = CreateVacations();
        vacations.Rows.Add(45, new DateTime(2026, 8, 3), new DateTime(2026, 8, 14), DBNull.Value);
        vacations.Rows.Add(46, new DateTime(2027, 12, 31), new DateTime(2028, 1, 2), "Cruza el limite final");

        using var factory = new NonWorkingDaysFactory(CreateWorker(), holidays, vacations, CreateDisabilities());
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(
            "/api/workers/42/non-working-days?from=2026-01-01&to=2027-12-31");

        var body = await AssertResponse(response, HttpStatusCode.OK, 1);
        var data = body.GetProperty("data");
        Assert.Equal("2026-01-01", data.GetProperty("desde").GetString());
        Assert.Equal("2027-12-31", data.GetProperty("hasta").GetString());

        var returnedHolidays = data.GetProperty("festivos");
        Assert.Equal(2, returnedHolidays.GetArrayLength());
        Assert.Equal(11, returnedHolidays[0].GetProperty("id").GetInt32());
        Assert.Equal("2026-01-01", returnedHolidays[0].GetProperty("fecha").GetString());
        Assert.True(returnedHolidays[0].GetProperty("esOficial").GetBoolean());
        Assert.Equal(12, returnedHolidays[1].GetProperty("id").GetInt32());
        Assert.False(returnedHolidays[1].GetProperty("esOficial").GetBoolean());

        var returnedVacations = data.GetProperty("vacaciones");
        Assert.Equal(2, returnedVacations.GetArrayLength());
        Assert.Equal(45, returnedVacations[0].GetProperty("id").GetInt32());
        Assert.Equal("2026-08-03", returnedVacations[0].GetProperty("fechaInicio").GetString());
        Assert.Equal("2026-08-14", returnedVacations[0].GetProperty("fechaFin").GetString());
        Assert.Equal(JsonValueKind.Null, returnedVacations[0].GetProperty("observaciones").ValueKind);
        Assert.Equal(46, returnedVacations[1].GetProperty("id").GetInt32());

        Assert.Contains("Estatus = 1", factory.Commands[1].Object.CommandText);
        Assert.Contains("Fecha >= @from", factory.Commands[1].Object.CommandText);
        Assert.Contains("Fecha <= @to", factory.Commands[1].Object.CommandText);
        Assert.Contains("EsOficial", factory.Commands[1].Object.CommandText);
        Assert.Contains("IDTrabajador = @idTrabajador", factory.Commands[2].Object.CommandText);
        Assert.Contains("Estatus = 1", factory.Commands[2].Object.CommandText);
        Assert.Contains("FechaInicio <= @to", factory.Commands[2].Object.CommandText);
        Assert.Contains("FechaFin >= @from", factory.Commands[2].Object.CommandText);

        AssertParameter(factory.Parameters[0][0], "@idTrabajador", DbType.Int32, 42);
        AssertParameter(factory.Parameters[1][0], "@from", DbType.Date, new DateTime(2026, 1, 1));
        AssertParameter(factory.Parameters[1][1], "@to", DbType.Date, new DateTime(2027, 12, 31));
        AssertParameter(factory.Parameters[2][0], "@idTrabajador", DbType.Int32, 42);
        AssertParameter(factory.Parameters[2][1], "@from", DbType.Date, new DateTime(2026, 1, 1));
        AssertParameter(factory.Parameters[2][2], "@to", DbType.Date, new DateTime(2027, 12, 31));
    }

    [Fact]
    public async Task DisabilityPeriodsUseInclusiveOverlapAndReturnOnlyIdAndOriginalDates()
    {
        var disabilities = CreateDisabilities();
        disabilities.Rows.Add(51, new DateTime(2025, 12, 30), new DateTime(2026, 1, 1));
        disabilities.Rows.Add(52, new DateTime(2027, 12, 31), new DateTime(2028, 1, 2));
        using var factory = new NonWorkingDaysFactory(
            CreateWorker(), CreateHolidays(), CreateVacations(), disabilities);
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(
            "/api/workers/42/non-working-days?from=2026-01-01&to=2027-12-31");

        var data = (await AssertResponse(response, HttpStatusCode.OK, 1)).GetProperty("data");
        var periods = data.GetProperty("incapacidad");
        Assert.Equal(2, periods.GetArrayLength());
        Assert.Equal(new[] { "fechaFin", "fechaInicio", "id" },
            periods[0].EnumerateObject().Select(property => property.Name).OrderBy(name => name));
        Assert.Equal(51, periods[0].GetProperty("id").GetInt32());
        Assert.Equal("2025-12-30", periods[0].GetProperty("fechaInicio").GetString());
        Assert.Equal("2026-01-01", periods[0].GetProperty("fechaFin").GetString());
        Assert.Equal(52, periods[1].GetProperty("id").GetInt32());
        Assert.Equal("2027-12-31", periods[1].GetProperty("fechaInicio").GetString());
        Assert.Equal("2028-01-02", periods[1].GetProperty("fechaFin").GetString());

        var sql = factory.Commands[3].Object.CommandText;
        Assert.Contains("SELECT ID, FechaInicio, FechaFin", sql);
        Assert.Contains("FROM dbo.MM_TRABAJADOR_INCAPACIDADES", sql);
        Assert.Contains("IDTrabajador = @idTrabajador", sql);
        Assert.Contains("Estatus = 1", sql);
        Assert.Contains("FechaInicio <= @to", sql);
        Assert.Contains("FechaFin >= @from", sql);
        AssertParameter(factory.Parameters[3][0], "@idTrabajador", DbType.Int32, 42);
        AssertParameter(factory.Parameters[3][1], "@from", DbType.Date, new DateTime(2026, 1, 1));
        AssertParameter(factory.Parameters[3][2], "@to", DbType.Date, new DateTime(2027, 12, 31));
    }

    [Theory]
    [InlineData("abc", "2026-01-01", "2027-12-31")]
    [InlineData("42", "2026-02-30", "2027-12-31")]
    [InlineData("42", "2026-1-01", "2027-12-31")]
    [InlineData("42", "2026-01-01", "not-a-date")]
    [InlineData("42", "2027-01-01", "2026-12-31")]
    public async Task InvalidWorkerOrDateRangeIsRejectedWithoutDatabaseAccess(
        string workerId,
        string from,
        string to)
    {
        using var factory = new NonWorkingDaysFactory(CreateWorker());
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(
            $"/api/workers/{workerId}/non-working-days?from={from}&to={to}");

        await AssertResponse(response, HttpStatusCode.BadRequest, 0);
        factory.ConnectionFactory.Verify(item => item.CreateConnection(), Times.Never);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task MissingOrInactiveWorkerReturnsBusinessWarning(bool exists, bool active)
    {
        using var factory = new NonWorkingDaysFactory(CreateWorker(exists, active));
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(
            "/api/workers/42/non-working-days?from=2026-01-01&to=2027-12-31");

        var body = await AssertResponse(response, HttpStatusCode.BadRequest, 2);
        Assert.Contains("no existe o esta inactivo", body.GetProperty("mensaje").GetString());
        Assert.Single(factory.Commands);
    }

    [Fact]
    public async Task EmptyResultsReturnPresentEmptyArrays()
    {
        using var factory = new NonWorkingDaysFactory(
            CreateWorker(),
            CreateHolidays(),
            CreateVacations(),
            CreateDisabilities());
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(
            "/api/workers/42/non-working-days?from=2026-01-01&to=2027-12-31");

        var data = (await AssertResponse(response, HttpStatusCode.OK, 1)).GetProperty("data");
        Assert.Equal(JsonValueKind.Array, data.GetProperty("festivos").ValueKind);
        Assert.Empty(data.GetProperty("festivos").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, data.GetProperty("vacaciones").ValueKind);
        Assert.Empty(data.GetProperty("vacaciones").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, data.GetProperty("incapacidad").ValueKind);
        Assert.Empty(data.GetProperty("incapacidad").EnumerateArray());
    }

    [Fact]
    public async Task DisabilityQueryFailureReturnsErrorWithoutPartialData()
    {
        using var factory = new NonWorkingDaysFactory(
            CreateWorker(), CreateHolidays(), CreateVacations(), CreateDisabilities())
        {
            FailDisabilityQuery = true
        };
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(
            "/api/workers/42/non-working-days?from=2026-01-01&to=2027-12-31");

        var body = await AssertResponse(response, HttpStatusCode.InternalServerError, 0);
        Assert.DoesNotContain("database-detail", body.GetRawText());
    }

    [Fact]
    public async Task MissingApiKeyBlocksDatabaseAccess()
    {
        using var factory = new NonWorkingDaysFactory(CreateWorker());
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        using var response = await client.GetAsync(
            "/api/workers/42/non-working-days?from=2026-01-01&to=2027-12-31");

        await AssertResponse(response, HttpStatusCode.Unauthorized, 0);
        factory.ConnectionFactory.Verify(item => item.CreateConnection(), Times.Never);
    }

    [Fact]
    public async Task SwaggerIncludesRouteAndResponseCodes()
    {
        using var factory = new NonWorkingDaysFactory(CreateWorker());
        using var client = CreateClient(factory);
        using var response = await client.GetAsync("/swagger/v1/swagger.json");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var operation = document.RootElement.GetProperty("paths")
            .GetProperty("/api/workers/{idTrabajador}/non-working-days")
            .GetProperty("get");
        foreach (var status in new[] { "200", "400", "401", "500" })
            Assert.True(operation.GetProperty("responses").TryGetProperty(status, out _));
    }

    private static HttpClient CreateClient(NonWorkingDaysFactory factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        client.DefaultRequestHeaders.Add("X-Api-Key", "non-working-days-test-key");
        return client;
    }

    private static async Task<JsonElement> AssertResponse(
        HttpResponseMessage response,
        HttpStatusCode status,
        int exito)
    {
        Assert.Equal(status, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var body = document.RootElement.Clone();
        Assert.Equal(new[] { "data", "exito", "mensaje" },
            body.EnumerateObject().Select(property => property.Name).OrderBy(name => name));
        Assert.Equal(exito, body.GetProperty("exito").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("mensaje").GetString()));
        if (exito != 1)
            Assert.Equal(JsonValueKind.Null, body.GetProperty("data").ValueKind);
        return body;
    }

    private static void AssertParameter(
        Mock<DbParameter> parameter,
        string name,
        DbType type,
        object value)
    {
        Assert.Equal(name, parameter.Object.ParameterName);
        Assert.Equal(type, parameter.Object.DbType);
        Assert.Equal(value, parameter.Object.Value);
    }

    private static DataTable CreateWorker(bool exists = true, bool active = true)
    {
        var table = new DataTable();
        table.Columns.Add("status", typeof(object));
        if (exists)
            table.Rows.Add(active);
        return table;
    }

    private static DataTable CreateHolidays()
    {
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("Fecha", typeof(DateTime));
        table.Columns.Add("Descripcion", typeof(object));
        table.Columns.Add("EsOficial", typeof(bool));
        return table;
    }

    private static DataTable CreateVacations()
    {
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("FechaInicio", typeof(DateTime));
        table.Columns.Add("FechaFin", typeof(DateTime));
        table.Columns.Add("Observaciones", typeof(object));
        return table;
    }

    private static DataTable CreateDisabilities()
    {
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("FechaInicio", typeof(DateTime));
        table.Columns.Add("FechaFin", typeof(DateTime));
        return table;
    }

    private sealed class NonWorkingDaysFactory(params DataTable[] resultTables) : WebApplicationFactory<Program>
    {
        private readonly Queue<DataTable> _resultTables = new(resultTables);

        public Mock<ISqlConnectionFactory> ConnectionFactory { get; } = new();
        public List<Mock<DbCommand>> Commands { get; } = [];
        public List<List<Mock<DbParameter>>> Parameters { get; } = [];
        public bool FailDisabilityQuery { get; init; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ApiSettings:ApiKey"] = "non-working-days-test-key"
                }));
            builder.ConfigureTestServices(services =>
            {
                var connection = new Mock<DbConnection>();
                connection.Setup(item => item.OpenAsync(It.IsAny<CancellationToken>()))
                    .Returns(Task.CompletedTask);
                connection.Protected().Setup<DbCommand>("CreateDbCommand").Returns(CreateCommand);
                ConnectionFactory.Setup(item => item.CreateConnection()).Returns(connection.Object);
                services.RemoveAll<ISqlConnectionFactory>();
                services.AddSingleton(ConnectionFactory.Object);
            });
        }

        private DbCommand CreateCommand()
        {
            var table = _resultTables.Dequeue();
            var command = new Mock<DbCommand>();
            var parameters = new List<Mock<DbParameter>>();
            command.SetupAllProperties();
            command.Protected()
                .Setup<DbParameter>("CreateDbParameter")
                .Returns(() =>
                {
                    var parameter = new Mock<DbParameter>();
                    parameter.SetupAllProperties();
                    parameters.Add(parameter);
                    return parameter.Object;
                });
            command.Protected()
                .Setup<DbParameterCollection>("DbParameterCollection")
                .Returns(Mock.Of<DbParameterCollection>());
            var execute = command.Protected()
                .Setup<Task<DbDataReader>>(
                    "ExecuteDbDataReaderAsync",
                    ItExpr.IsAny<CommandBehavior>(),
                    ItExpr.IsAny<CancellationToken>());
            if (FailDisabilityQuery && Commands.Count == 3)
                execute.ThrowsAsync(new InvalidOperationException("database-detail"));
            else
                execute.Returns(() => Task.FromResult<DbDataReader>(table.CreateDataReader()));

            Commands.Add(command);
            Parameters.Add(parameters);
            return command.Object;
        }
    }
}
