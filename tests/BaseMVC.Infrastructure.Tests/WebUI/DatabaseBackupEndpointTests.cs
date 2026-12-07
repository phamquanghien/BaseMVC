using System.Net;
using System.Net.Http.Headers;
using BaseMVC.Infrastructure.DatabaseBackups;
using BaseMVC.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task Database_backup_and_restore_replace_data_and_reject_invalid_files()
    {
        using var factory = new UserManagementWebApplicationFactory(fileDatabase: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetPageTokenAsync(client, "/Admin/DatabaseBackup");
        await using (var walScope = factory.Services.CreateAsyncScope())
        {
            var walDb = walScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await walDb.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        using var missingToken = await client.PostAsync("/Admin/DatabaseBackup/restore", new MultipartFormDataContent());
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);

        using var download = await client.PostAsync("/Admin/DatabaseBackup/download",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/vnd.sqlite3", download.Content.Headers.ContentType?.MediaType);
        var backup = await download.Content.ReadAsByteArrayAsync();
        Assert.True(backup.Length > 0);

        const string laterUser = "after-backup@example.test";
        await factory.CreateUserAsync(laterUser, "AfterBackup123!");

        using var invalid = await UploadDatabaseAsync(client, token, "not a database"u8.ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True(await UserExistsAsync(factory, laterUser));

        var temp = Directory.CreateTempSubdirectory("basemvc-incompatible-test-");
        try
        {
            var path = Path.Combine(temp.FullName, "other.db");
            await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE Other (Id INTEGER);";
                await command.ExecuteNonQueryAsync();
            }
            using var incompatible = await UploadDatabaseAsync(client, token, await File.ReadAllBytesAsync(path));
            Assert.Equal(HttpStatusCode.BadRequest, incompatible.StatusCode);
            Assert.True(await UserExistsAsync(factory, laterUser));

            var alteredPath = Path.Combine(temp.FullName, "altered.db");
            await File.WriteAllBytesAsync(alteredPath, backup);
            await using (var connection = new SqliteConnection($"Data Source={alteredPath};Pooling=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """UPDATE "__EFMigrationsHistory" SET "ProductVersion" = 'invalid';""";
                await command.ExecuteNonQueryAsync();
            }
            using var wrongVersion = await UploadDatabaseAsync(client, token, await File.ReadAllBytesAsync(alteredPath));
            Assert.Equal(HttpStatusCode.BadRequest, wrongVersion.StatusCode);
            Assert.True(await UserExistsAsync(factory, laterUser));
        }
        finally
        {
            temp.Delete(recursive: true);
        }

        using var restored = await UploadDatabaseAsync(client, token, backup);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Contains("Khôi phục cơ sở dữ liệu thành công", await restored.Content.ReadAsStringAsync());
        Assert.False(await UserExistsAsync(factory, laterUser));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.AuditLogEntries.AnyAsync(entry =>
            entry.EventType == "DatabaseRestore" && entry.Outcome == "Succeeded"));
    }

    [Fact]
    public async Task Database_endpoints_enforce_independent_permissions_and_antiforgery()
    {
        using var factory = new UserManagementWebApplicationFactory(fileDatabase: true);
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonymousResponse = await anonymous.GetAsync("/Admin/DatabaseBackup");
        Assert.Equal(HttpStatusCode.Redirect, anonymousResponse.StatusCode);

        const string email = "backup-operator@example.test";
        await factory.CreateUserAsync(email, "BackupOperator123!");
        await factory.CreateRoleForUserAsync(email, "BackupOperator");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, email, "BackupOperator123!");
        using var forbidden = await client.GetAsync("/Admin/DatabaseBackup");
        Assert.Equal(HttpStatusCode.Redirect, forbidden.StatusCode);

        await factory.SetRolePermissionAsync("BackupOperator", "Permissions.Database.Backup", true);
        var token = await GetPageTokenAsync(client, "/Admin/DatabaseBackup");
        var backupPage = await client.GetStringAsync("/Admin/DatabaseBackup");
        Assert.Contains("Tải file sao lưu", backupPage);
        Assert.DoesNotContain("Khôi phục dữ liệu", backupPage);
        using var withoutToken = await client.PostAsync("/Admin/DatabaseBackup/download", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        using var forbiddenRestore = await UploadDatabaseAsync(client, token, "data"u8.ToArray());
        Assert.Equal(HttpStatusCode.Redirect, forbiddenRestore.StatusCode);
        using var download = await client.PostAsync("/Admin/DatabaseBackup/download",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        await factory.SetRolePermissionAsync("BackupOperator", "Permissions.Database.Backup", false);
        await factory.SetRolePermissionAsync("BackupOperator", "Permissions.Database.Restore", true);
        token = await GetPageTokenAsync(client, "/Admin/DatabaseBackup");
        var restorePage = await client.GetStringAsync("/Admin/DatabaseBackup");
        Assert.Contains("Khôi phục dữ liệu", restorePage);
        Assert.DoesNotContain("Tải file sao lưu", restorePage);
        using var forbiddenDownload = await client.PostAsync("/Admin/DatabaseBackup/download",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.Redirect, forbiddenDownload.StatusCode);
        using var permittedRestore = await UploadDatabaseAsync(client, token, "invalid"u8.ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, permittedRestore.StatusCode);
    }

    [Fact]
    public async Task Database_gate_waits_for_active_readers_and_blocks_new_ones_during_restore()
    {
        var gate = new DatabaseOperationGate();
        var firstReader = await gate.EnterReadAsync(CancellationToken.None);
        var writerTask = gate.EnterWriteAsync(CancellationToken.None);
        Assert.False(writerTask.IsCompleted);
        var nextReaderTask = gate.EnterReadAsync(CancellationToken.None);
        Assert.False(nextReaderTask.IsCompleted);
        await firstReader.DisposeAsync();
        var writer = await writerTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(nextReaderTask.IsCompleted);
        await writer.DisposeAsync();
        await using var nextReader = await nextReaderTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Restore_endpoint_waits_for_active_requests_before_processing()
    {
        using var factory = new UserManagementWebApplicationFactory(fileDatabase: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetPageTokenAsync(client, "/Admin/DatabaseBackup");
        var gate = factory.Services.GetRequiredService<DatabaseOperationGate>();
        var reader = await gate.EnterReadAsync(CancellationToken.None);
        var restore = UploadDatabaseAsync(client, token, "invalid"u8.ToArray());
        try
        {
            Assert.NotSame(restore, await Task.WhenAny(restore, Task.Delay(500)));
        }
        finally
        {
            await reader.DisposeAsync();
        }
        using var response = await restore.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> UploadDatabaseAsync(HttpClient client, string token, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(token), "__RequestVerificationToken");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "database", "backup.db");
        return await client.PostAsync("/Admin/DatabaseBackup/restore", form);
    }

    private static async Task<bool> UserExistsAsync(UserManagementWebApplicationFactory factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AnyAsync(user => user.Email == email);
    }
}
