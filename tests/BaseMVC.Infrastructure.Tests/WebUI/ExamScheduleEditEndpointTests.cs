using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BaseMVC.Domain.Exams;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task It_standard_schedule_can_be_edited_without_changing_student_identity()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "SVEDIT01");
        var exam = await CreateItExamAsync(factory, client, token);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "ExamDate", "Session", "ExamDuration", "ExamRoom", "RetentionNote", "RetainedSection"
        };
        var workbook = BuildItWorkbook(headers,
            ["1", "SVEDIT01", "", "", "20/11/2026", "Ca 1", "9h30-11h30", "P.101", "", ""]);
        using var import = await PostExamImportAsync(client, token, exam.Id, "Candidates", "ReplaceAll", workbook);
        import.EnsureSuccessStatusCode();

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        page.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var data = json.RootElement;
        Assert.Contains(data.GetProperty("editableFields").EnumerateArray(),
            field => field.GetProperty("key").GetString() == "examDate");
        var row = Assert.Single(data.GetProperty("items").EnumerateArray().ToArray());
        var recordId = row.GetProperty("id").GetString();
        Assert.NotNull(recordId);

        using var identityUpdate = new HttpRequestMessage(HttpMethod.Put, $"/Admin/Exams/{exam.Id}/data/{recordId}")
        {
            Content = JsonContent.Create(new { values = new { studentCode = "SV-OTHER" } })
        };
        identityUpdate.Headers.Add("RequestVerificationToken", token);
        using var rejectedIdentityUpdate = await client.SendAsync(identityUpdate);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedIdentityUpdate.StatusCode);

        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, $"/Admin/Exams/{exam.Id}/data/{recordId}")
        {
            Content = JsonContent.Create(new
            {
                values = new { examDate = "21/11/2026", session = "Ca 2", examRoom = "P.205" }
            })
        };
        updateRequest.Headers.Add("RequestVerificationToken", token);
        using var updated = await client.SendAsync(updateRequest);
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);

        using var refreshed = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        refreshed.EnsureSuccessStatusCode();
        using var refreshedJson = JsonDocument.Parse(await refreshed.Content.ReadAsStringAsync());
        var updatedRow = Assert.Single(refreshedJson.RootElement.GetProperty("items").EnumerateArray().ToArray());
        Assert.Equal("21/11/2026", updatedRow.GetProperty("examDate").GetString());
        Assert.Equal("Ca 2", updatedRow.GetProperty("session").GetString());
        Assert.Equal("P.205", updatedRow.GetProperty("examRoom").GetString());
        Assert.Equal("SVEDIT01", updatedRow.GetProperty("studentCode").GetString());
    }

    [Fact]
    public async Task It_standard_schedule_upload_updates_existing_students_adds_new_and_locks_after_results()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "ITOLD01", "ITOLD02", "ITOLD03", "ITOLD04", "ITKEEP05", "ITNEW06");
        var exam = await CreateItExamAsync(factory, client, token);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "ExamDate", "Session", "ExamDuration",
            "ExamRoom", "RetentionNote", "RetainedSection"
        };
        var initialRows = new[]
        {
            new[] { "1", "ITOLD01", "", "", "20/11/2026", "Ca 1", "09:00-11:00", "P.101", "", "" },
            new[] { "2", "ITOLD02", "", "", "20/11/2026", "Ca 1", "09:00-11:00", "P.102", "", "" },
            new[] { "3", "ITOLD03", "", "", "20/11/2026", "Ca 1", "09:00-11:00", "P.103", "", "" },
            new[] { "4", "ITOLD04", "", "", "20/11/2026", "Ca 1", "09:00-11:00", "P.104", "", "" },
            new[] { "5", "ITKEEP05", "", "", "20/11/2026", "Ca 1", "09:00-11:00", "P.105", "", "" }
        };
        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "ReplaceAll", BuildItWorkbook(headers, initialRows));
        initial.EnsureSuccessStatusCode();

        var changedRows = new[]
        {
            new[] { "1", "ITOLD01", "", "", "21/11/2026", "Ca 2", "13:00-15:00", "P.201", "Đổi lịch", "" },
            new[] { "2", "ITOLD02", "", "", "21/11/2026", "Ca 2", "13:00-15:00", "P.202", "Đổi lịch", "" },
            new[] { "3", "ITOLD03", "", "", "21/11/2026", "Ca 2", "13:00-15:00", "P.203", "Đổi lịch", "" },
            new[] { "4", "ITOLD04", "", "", "21/11/2026", "Ca 2", "13:00-15:00", "P.204", "Đổi lịch", "" },
            new[] { "5", "ITNEW06", "", "", "22/11/2026", "Ca 3", "15:00-17:00", "P.301", "Mới", "" }
        };
        using var scheduleUpload = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "UpsertSchedule", BuildItWorkbook(headers, changedRows));
        scheduleUpload.EnsureSuccessStatusCode();
        var uploadResult = await scheduleUpload.Content.ReadFromJsonAsync<ExamImportResultDto>();
        Assert.Equal(5, uploadResult!.ImportedCount);

        using var data = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&pageSize=10");
        using var dataJson = JsonDocument.Parse(await data.Content.ReadAsStringAsync());
        Assert.Equal(6, dataJson.RootElement.GetProperty("totalCount").GetInt32());
        var rows = dataJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal("P.201", rows.Single(row => row.GetProperty("studentCode").GetString() == "ITOLD01").GetProperty("examRoom").GetString());
        Assert.Equal("P.105", rows.Single(row => row.GetProperty("studentCode").GetString() == "ITKEEP05").GetProperty("examRoom").GetString());
        Assert.Equal("P.301", rows.Single(row => row.GetProperty("studentCode").GetString() == "ITNEW06").GetProperty("examRoom").GetString());
        var recordId = rows[0].GetProperty("id").GetString();

        using var replace = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "ReplaceAll", BuildItWorkbook(headers, changedRows));
        Assert.Equal(HttpStatusCode.Conflict, replace.StatusCode);

        var resultHeaders = ResultHeaders;
        using var results = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(resultHeaders, ["1", "ITOLD01", "", "", "7", "8", "75", "Đạt", ""]));
        results.EnsureSuccessStatusCode();

        using var lockedData = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates");
        using var lockedJson = JsonDocument.Parse(await lockedData.Content.ReadAsStringAsync());
        Assert.Empty(lockedJson.RootElement.GetProperty("editableFields").EnumerateArray());

        using var update = new HttpRequestMessage(HttpMethod.Put, $"/Admin/Exams/{exam.Id}/data/{recordId}")
        {
            Content = JsonContent.Create(new { values = new { examRoom = "P.999" } })
        };
        update.Headers.Add("RequestVerificationToken", token);
        using var lockedUpdate = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.Conflict, lockedUpdate.StatusCode);
    }
}
