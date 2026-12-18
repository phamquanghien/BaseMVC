using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BaseMVC.Domain.Exams;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task Language_standard_schedule_can_be_edited()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "LANGEDIT01");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguageStandard);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "RetentionExam", "RetainedSection", "Note",
            "ExamDate", "Session", "ExamRoom", "ExamDateSpeaking", "SessionSpeaking", "ExamRoomSpeaking"
        };
        var workbook = BuildItWorkbook(headers,
            ["1", "LANGEDIT01", "", "", "", "Nghe", "", "20/11/2026", "Ca 1", "P.101", "21/11/2026", "Ca 1", "P.102"]);
        using var import = await PostExamImportAsync(client, token, exam.Id, "Candidates", "ReplaceAll", workbook);
        import.EnsureSuccessStatusCode();

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        page.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var data = json.RootElement;
        Assert.Contains(data.GetProperty("editableFields").EnumerateArray(),
            field => field.GetProperty("key").GetString() == "examDateSpeaking");
        var row = Assert.Single(data.GetProperty("items").EnumerateArray().ToArray());
        var recordId = row.GetProperty("id").GetString();

        using var update = new HttpRequestMessage(HttpMethod.Put, $"/Admin/Exams/{exam.Id}/data/{recordId}")
        {
            Content = JsonContent.Create(new
            {
                values = new { examDate = "22/11/2026", examDateSpeaking = "23/11/2026", examRoom = "P.205" }
            })
        };
        update.Headers.Add("RequestVerificationToken", token);
        using var response = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        using var refreshed = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        refreshed.EnsureSuccessStatusCode();
        using var refreshedJson = JsonDocument.Parse(await refreshed.Content.ReadAsStringAsync());
        var updatedRow = Assert.Single(refreshedJson.RootElement.GetProperty("items").EnumerateArray().ToArray());
        Assert.Equal("22/11/2026", updatedRow.GetProperty("examDate").GetString());
        Assert.Equal("23/11/2026", updatedRow.GetProperty("examDateSpeaking").GetString());
        Assert.Equal("P.205", updatedRow.GetProperty("examRoom").GetString());
        Assert.Equal("LANGEDIT01", updatedRow.GetProperty("studentCode").GetString());
    }

    [Fact]
    public async Task Language_standard_schedule_upload_updates_existing_and_adds_new()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "LANGUP01", "LANGUP02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguageStandard);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "RetentionExam", "RetainedSection", "Note",
            "ExamDate", "Session", "ExamRoom", "ExamDateSpeaking", "SessionSpeaking", "ExamRoomSpeaking"
        };
        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "LANGUP01", "", "", "", "", "", "20/11/2026", "Ca 1", "P.101", "21/11/2026", "Ca 1", "P.102"]));
        initial.EnsureSuccessStatusCode();

        using var upload = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "UpsertSchedule",
            BuildItWorkbook(headers,
                ["1", "LANGUP01", "", "", "", "Nghe", "Đổi lịch", "22/11/2026", "Ca 2", "P.201", "23/11/2026", "Ca 2", "P.202"],
                ["2", "LANGUP02", "", "", "", "", "Mới", "24/11/2026", "Ca 3", "P.301", "25/11/2026", "Ca 3", "P.302"]));
        upload.EnsureSuccessStatusCode();
        var result = await upload.Content.ReadFromJsonAsync<ExamImportResultDto>();
        Assert.Equal(2, result!.ImportedCount);

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&pageSize=10");
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        Assert.Equal(2, json.RootElement.GetProperty("totalCount").GetInt32());
        var rows = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal("P.202", rows.Single(row => row.GetProperty("studentCode").GetString() == "LANGUP01").GetProperty("examRoomSpeaking").GetString());
        Assert.Equal("P.301", rows.Single(row => row.GetProperty("studentCode").GetString() == "LANGUP02").GetProperty("examRoom").GetString());
    }
}
