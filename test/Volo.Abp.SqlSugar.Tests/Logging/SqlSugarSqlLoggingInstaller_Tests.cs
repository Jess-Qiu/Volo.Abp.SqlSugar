using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shouldly;
using SqlSugar;
using Xunit;

namespace Volo.Abp.SqlSugar.Logging;

public class SqlSugarSqlLoggingInstaller_Tests : IDisposable
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        $"sql-logging-tests-{Guid.NewGuid():N}.db"
    );
    private readonly SqlLoggingTestLoggerProvider _loggerProvider = new();
    private readonly TestSqlLoggingOptionsMonitor _optionsMonitor = new();

    private AbpSqlSugarSqlLoggingOptions Options => _optionsMonitor.CurrentValue;

    [Fact]
    public void Default_Options_Should_Have_Expected_Four_Values()
    {
        var options = new AbpSqlSugarSqlLoggingOptions();

        options.IsEnabled.ShouldBeFalse();
        options.ExecutingLogLevel.ShouldBe(LogLevel.Debug);
        options.ExecutedLogLevel.ShouldBe(LogLevel.Information);
        options.ErrorLogLevel.ShouldBe(LogLevel.Error);
    }

    [Fact]
    public void Disabled_By_Default_Should_Not_Log_And_Should_Preserve_Existing_Callback_Without_Duplicate()
    {
        var userCallbackCount = 0;
        var config = CreateConfig();
        config.AopEvents.OnLogExecuting += (_, _) => userCallbackCount++;

        var installer = CreateInstaller();
        installer.Install(config);
        installer.Install(config);

        using var client = new SqlSugarClient(config);
        client.Ado.ExecuteCommand("SELECT 1");

        userCallbackCount.ShouldBe(1);
        GetSqlLogs().ShouldBeEmpty();

        Options.IsEnabled = true;
        client.Ado.ExecuteCommand("SELECT 1");

        userCallbackCount.ShouldBe(2);
        GetSqlLogs().Count.ShouldBe(2);
    }

    [Fact]
    public void Executing_And_Executed_Should_Pair_By_ExecutionId_With_Elapsed_And_Parameters()
    {
        Options.IsEnabled = true;
        using var client = CreateClient(CreateInstaller());

        client.Ado.ExecuteCommand(
            "SELECT @Value AS Value",
            new SugarParameter[] { new("@Value", 42) }
        );

        var logs = GetSqlLogs();
        logs.Count.ShouldBe(2);
        logs[0].Message.ShouldContain("SQL executing");
        logs[0].LogLevel.ShouldBe(LogLevel.Debug);
        logs[0].Message.ShouldContain("@Value=42");
        logs[1].Message.ShouldContain("SQL executed");
        logs[1].LogLevel.ShouldBe(LogLevel.Information);
        logs[1].ExecutionId.ShouldBe(logs[0].ExecutionId);
        logs[1].ElapsedMs.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public void Sensitive_And_Long_Parameters_Should_Be_Masked_And_Truncated()
    {
        Options.IsEnabled = true;
        Options.ExecutingLogLevel = LogLevel.Debug;
        using var client = CreateClient(CreateInstaller());
        var longText = new string('N', 300);

        client.Ado.ExecuteCommand(
            "SELECT @Password, @NormalShort, @NormalLong",
            new SugarParameter[]
            {
                new("@Password", "super-secret-value"),
                new("@NormalShort", "visible-value"),
                new("@NormalLong", longText),
            }
        );

        var message = GetSqlLogs().Single(x => x.Message.Contains("SQL executed")).Message;
        message.ShouldNotContain("super-secret-value");
        message.ShouldContain("***");
        message.ShouldContain("visible-value");
        message.ShouldContain(new string('N', 128) + "...");
        message.ShouldNotContain(new string('N', 129));
    }

    [Fact]
    public void Error_Should_Log_Exception_And_Not_Log_Executed_And_Should_Not_Swallow_Exception()
    {
        Options.IsEnabled = true;
        using var client = CreateClient(CreateInstaller());

        var thrown = Should.Throw<Exception>(() =>
            client.Ado.ExecuteCommand("SELECT * FROM missing_aop_log_table")
        );
        thrown.ShouldNotBeNull();

        var logs = GetSqlLogs();
        logs.Count(x => x.Message.Contains("SQL executing")).ShouldBe(1);
        logs.Count(x => x.Message.Contains("SQL executed")).ShouldBe(0);

        var error = logs.Single(x => x.Message.Contains("SQL failed"));
        error.LogLevel.ShouldBe(LogLevel.Error);
        error.Exception.ShouldNotBeNull();
        error.Message.ShouldContain("missing_aop_log_table");
        error.ElapsedMs.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public void Custom_Log_Levels_Should_Be_Applied_And_Runtime_Switch_Should_Take_Effect()
    {
        Options.IsEnabled = true;
        Options.ExecutingLogLevel = LogLevel.Trace;
        Options.ExecutedLogLevel = LogLevel.Warning;
        Options.ErrorLogLevel = LogLevel.Critical;
        using var client = CreateClient(CreateInstaller());

        client.Ado.ExecuteCommand("SELECT 1");

        var logs = GetSqlLogs();
        logs[0].LogLevel.ShouldBe(LogLevel.Trace);
        logs[1].LogLevel.ShouldBe(LogLevel.Warning);

        _loggerProvider.Clear();
        Options.IsEnabled = false;
        client.Ado.ExecuteCommand("SELECT 1");
        GetSqlLogs().ShouldBeEmpty();

        Options.IsEnabled = true;
        Should.Throw<Exception>(() =>
            client.Ado.ExecuteCommand("SELECT * FROM still_missing_aop_log_table")
        );
        GetSqlLogs().ShouldContain(x => x.LogLevel == LogLevel.Critical);
    }

    private AbpSqlSugarSqlLoggingInstaller CreateInstaller()
    {
        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddProvider(_loggerProvider);
        });
        return new AbpSqlSugarSqlLoggingInstaller(loggerFactory, _optionsMonitor);
    }

    private ConnectionConfig CreateConfig()
    {
        return new ConnectionConfig
        {
            ConfigId = Guid.NewGuid().ToString("N"),
            DbType = DbType.Sqlite,
            ConnectionString = $"Data Source={_databasePath}",
            IsAutoCloseConnection = true,
            AopEvents = new AopEvents(),
        };
    }

    private SqlSugarClient CreateClient(IAbpSqlSugarSqlLoggingInstaller installer)
    {
        var config = CreateConfig();
        installer.Install(config);
        return new SqlSugarClient(config);
    }

    private System.Collections.Generic.IReadOnlyList<CapturedSqlLog> GetSqlLogs()
    {
        return _loggerProvider
            .GetLogs()
            .Where(x => x.CategoryName == AbpSqlSugarSqlLoggingInstaller.LoggerCategoryName)
            .ToList();
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
        catch (IOException)
        {
            // 临时文件删除失败不影响测试结果。
        }
    }

    private sealed class TestSqlLoggingOptionsMonitor
        : IOptionsMonitor<AbpSqlSugarSqlLoggingOptions>
    {
        public AbpSqlSugarSqlLoggingOptions CurrentValue { get; } = new();

        public AbpSqlSugarSqlLoggingOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<AbpSqlSugarSqlLoggingOptions, string?> listener) =>
            null;
    }
}
