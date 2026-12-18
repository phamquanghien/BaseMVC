using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BaseMVC.Domain.Exams;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task It_mock_online_schedule_can_be_edited()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "ITMOCK01");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItMockOnline);
        var headers = new[]
        {
            "STT", "Mã sinh viên", "Họ đệm", "Tên", "Tên phòng thi trên Microsoft Teams", "Ngày thi thử",
            "Thời gian bắt đầu đăng nhập Microsoft Teams trên thiết bị 1",
            "Thời gian bắt đầu đăng nhập HUMG e-Exams trên thiết bị 2", "Ghi chú/Đợt BL", "Phần bảo lưu"
        };
        var workbook = BuildItWorkbook(headers,
            ["1", "ITMOCK01", "", "", "Teams-01", "20/11/2026", "08:00", "08:15", "Đợt 1", "Thực hành"]);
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
                values = new { mockExamDate = "22/11/2026", microsoftTeamsRoomName = "Teams-Updated", teamsDeviceLoginStartTime = "09:00" }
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
        Assert.Equal("Teams-Updated", updatedRow.GetProperty("microsoftTeamsRoomName").GetString());
        Assert.Equal("09:00", updatedRow.GetProperty("teamsDeviceLoginStartTime").GetString());
        Assert.Equal("ITMOCK01", updatedRow.GetProperty("studentCode").GetString());
    }

    [Fact]
    public async Task It_mock_online_schedule_upload_updates_existing_and_adds_new()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "ITMOCKUP01", "ITMOCKUP02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItMockOnline);
        var headers = new[]
        {
            "STT", "Mã sinh viên", "Họ đệm", "Tên", "Tên phòng thi trên Microsoft Teams", "Ngày thi thử",
            "Thời gian bắt đầu đăng nhập Microsoft Teams trên thiết bị 1",
            "Thời gian bắt đầu đăng nhập HUMG e-Exams trên thiết bị 2", "Ghi chú/Đợt BL", "Phần bảo lưu"
        };
        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "ITMOCKUP01", "", "", "Teams-01", "20/11/2026", "08:00", "08:15", "Đợt 1", "Thực hành"]));
        initial.EnsureSuccessStatusCode();

        using var upload = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "UpsertSchedule",
            BuildItWorkbook(headers,
                ["1", "ITMOCKUP01", "", "", "Teams-Updated", "22/11/2026", "09:00", "09:15", "Đợt 2", "Lý thuyết"],
                ["2", "ITMOCKUP02", "", "", "Teams-New", "23/11/2026", "10:00", "10:15", "Đợt 3", "Thực hành"]));
        upload.EnsureSuccessStatusCode();

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&pageSize=10");
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var rows = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal("Teams-Updated", rows.Single(row => row.GetProperty("studentCode").GetString() == "ITMOCKUP01").GetProperty("microsoftTeamsRoomName").GetString());
        Assert.Equal("Teams-New", rows.Single(row => row.GetProperty("studentCode").GetString() == "ITMOCKUP02").GetProperty("microsoftTeamsRoomName").GetString());
    }
}
