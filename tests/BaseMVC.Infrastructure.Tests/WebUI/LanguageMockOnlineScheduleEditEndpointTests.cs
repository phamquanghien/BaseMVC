using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BaseMVC.Domain.Exams;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task Language_mock_online_schedule_can_be_edited()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "LANGMOCK01");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguageMockOnline);
        var headers = new[]
        {
            "STT", "Mã sinh viên", "Họ đệm", "Tên", "Ngày thi thử", "Phòng thi thử",
            "Thời gian đăng nhập Ms TEAMS", "Thời gian đăng nhập SEB", "Phần bảo lưu", "Đợt bảo lưu"
        };
        var workbook = BuildItWorkbook(headers,
            ["1", "LANGMOCK01", "", "", "20/11/2026", "P.101", "08:00", "08:15", "Nghe", "Đợt 1"]);
        using var import = await PostExamImportAsync(client, token, exam.Id, "Candidates", "ReplaceAll", workbook);
        import.EnsureSuccessStatusCode();

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        page.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var row = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToArray());
        var recordId = row.GetProperty("id").GetString();

        using var update = new HttpRequestMessage(HttpMethod.Put, $"/Admin/Exams/{exam.Id}/data/{recordId}")
        {
            Content = JsonContent.Create(new
            {
                values = new { mockExamDate = "22/11/2026", mockExamRoom = "P.205", sebLoginStartTime = "09:15", retentionBatch = "Đợt 2" }
            })
        };
        update.Headers.Add("RequestVerificationToken", token);
        using var response = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        using var refreshed = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        refreshed.EnsureSuccessStatusCode();
        using var refreshedJson = JsonDocument.Parse(await refreshed.Content.ReadAsStringAsync());
        var updatedRow = Assert.Single(refreshedJson.RootElement.GetProperty("items").EnumerateArray().ToArray());
        Assert.Equal("22/11/2026", updatedRow.GetProperty("mockExamDate").GetString());
        Assert.Equal("P.205", updatedRow.GetProperty("mockExamRoom").GetString());
        Assert.Equal("09:15", updatedRow.GetProperty("sebLoginStartTime").GetString());
        Assert.Equal("Đợt 2", updatedRow.GetProperty("retentionBatch").GetString());
        Assert.Equal("LANGMOCK01", updatedRow.GetProperty("studentCode").GetString());
    }

    [Fact]
    public async Task Language_mock_online_schedule_upload_updates_existing_and_adds_new()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "LANGMOCKUP01", "LANGMOCKUP02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguageMockOnline);
        var headers = new[]
        {
            "STT", "Mã sinh viên", "Họ đệm", "Tên", "Ngày thi thử", "Phòng thi thử",
            "Thời gian đăng nhập Ms TEAMS", "Thời gian đăng nhập SEB", "Phần bảo lưu", "Đợt bảo lưu"
        };
        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "LANGMOCKUP01", "", "", "20/11/2026", "P.101", "08:00", "08:15", "Nghe", "Đợt 1"]));
        initial.EnsureSuccessStatusCode();

        using var upload = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "UpsertSchedule",
            BuildItWorkbook(headers,
                ["1", "LANGMOCKUP01", "", "", "22/11/2026", "P.201", "09:00", "09:15", "Đọc", "Đợt 2"],
                ["2", "LANGMOCKUP02", "", "", "23/11/2026", "P.301", "10:00", "10:15", "Nói", "Đợt 3"]));
        upload.EnsureSuccessStatusCode();

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&pageSize=10");
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var rows = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal("P.201", rows.Single(row => row.GetProperty("studentCode").GetString() == "LANGMOCKUP01").GetProperty("mockExamRoom").GetString());
        Assert.Equal("P.301", rows.Single(row => row.GetProperty("studentCode").GetString() == "LANGMOCKUP02").GetProperty("mockExamRoom").GetString());
    }
}
