using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BaseMVC.Domain.Exams;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task It_basic_certificate_schedule_can_be_edited_without_changing_candidate_identity()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItBasicCertificate);
        var headers = new[]
        {
            "STT", "IdentityNumber", "CandidateNumber", "LastName", "FirstName", "DateOfBirth", "Gender",
            "Ethnicity", "BirthProvince", "Note", "ExamDate", "Session", "ExamDuration", "ExamRoom"
        };
        var workbook = BuildItWorkbook(headers,
            ["1", "001234567890", "CC0001", "Nguyễn", "An", "01/01/2000", "Nam", "Kinh", "Hà Nội", "Lịch thi", "20/11/2026", "Ca 1", "09h00-11h00", "P.101"]);
        using var import = await PostExamImportAsync(client, token, exam.Id, "Candidates", "ReplaceAll", workbook);
        import.EnsureSuccessStatusCode();

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&search=001234567890");
        page.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var fields = json.RootElement.GetProperty("editableFields").EnumerateArray().ToArray();
        Assert.Contains(fields, field => field.GetProperty("key").GetString() == "examDate");
        Assert.DoesNotContain(fields, field => field.GetProperty("key").GetString() == "identityNumber");
        var row = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToArray());
        var recordId = row.GetProperty("id").GetString();

        using var update = new HttpRequestMessage(HttpMethod.Put, $"/Admin/Exams/{exam.Id}/data/{recordId}")
        {
            Content = JsonContent.Create(new
            {
                values = new { examDate = "22/11/2026", session = "Ca 2", examRoom = "P.205", note = "Đã đổi lịch" }
            })
        };
        update.Headers.Add("RequestVerificationToken", token);
        using var response = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        using var refreshed = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&search=001234567890");
        refreshed.EnsureSuccessStatusCode();
        using var refreshedJson = JsonDocument.Parse(await refreshed.Content.ReadAsStringAsync());
        var updatedRow = Assert.Single(refreshedJson.RootElement.GetProperty("items").EnumerateArray().ToArray());
        Assert.Equal("22/11/2026", updatedRow.GetProperty("examDate").GetString());
        Assert.Equal("Ca 2", updatedRow.GetProperty("session").GetString());
        Assert.Equal("P.205", updatedRow.GetProperty("examRoom").GetString());
        Assert.Equal("Đã đổi lịch", updatedRow.GetProperty("note").GetString());
        Assert.Equal("001234567890", updatedRow.GetProperty("identityNumber").GetString());
        Assert.Equal("CC0001", updatedRow.GetProperty("candidateNumber").GetString());
    }

    [Fact]
    public async Task It_basic_certificate_schedule_upload_updates_existing_and_adds_new_without_changing_identity()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItBasicCertificate);
        var headers = new[]
        {
            "STT", "IdentityNumber", "CandidateNumber", "LastName", "FirstName", "DateOfBirth", "Gender",
            "Ethnicity", "BirthProvince", "Note", "ExamDate", "Session", "ExamDuration", "ExamRoom"
        };
        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "001234567890", "CC0001", "Nguyễn Văn", "An", "01/01/2000", "Nam", "Kinh", "Hà Nội", "Cũ", "20/11/2026", "Ca 1", "09:00-11:00", "P.101"]));
        initial.EnsureSuccessStatusCode();

        using var upload = await PostExamImportAsync(
            client, token, exam.Id, "Candidates", "UpsertSchedule",
            BuildItWorkbook(headers,
                ["1", "001234567890", "CC0001", "Tên đổi", "Sai", "02/02/2001", "Nữ", "Khác", "Khác", "Đổi lịch", "22/11/2026", "Ca 2", "13:00-15:00", "P.201"],
                ["2", "001234567891", "CC0002", "Trần", "Bình", "02/02/2000", "Nam", "", "", "Mới", "23/11/2026", "Ca 3", "15:00-17:00", "P.301"]));
        upload.EnsureSuccessStatusCode();
        var result = await upload.Content.ReadFromJsonAsync<ExamImportResultDto>();
        Assert.Equal(2, result!.ImportedCount);

        using var page = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Candidates&pageSize=10");
        using var json = JsonDocument.Parse(await page.Content.ReadAsStringAsync());
        var rows = json.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        var existing = rows.Single(row => row.GetProperty("identityNumber").GetString() == "001234567890");
        Assert.Equal("P.201", existing.GetProperty("examRoom").GetString());
        Assert.Equal("Nguyễn Văn", existing.GetProperty("lastName").GetString());
        Assert.Equal("01/01/2000", existing.GetProperty("dateOfBirth").GetString());
        Assert.Equal("P.301", rows.Single(row => row.GetProperty("identityNumber").GetString() == "001234567891").GetProperty("examRoom").GetString());
    }
}
