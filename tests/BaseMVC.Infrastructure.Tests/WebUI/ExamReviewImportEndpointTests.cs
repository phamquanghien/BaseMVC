using System.Net;
using System.Text.Json;
using BaseMVC.Domain.Exams;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    [Fact]
    public async Task It_standard_result_review_updates_existing_results_atomically()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "REVIT01", "REVIT02", "REVIT03");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItStandard);

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(ResultHeaders,
                ["1", "REVIT01", "", "", "7", "8", "75", "Đạt", "Cũ 1"],
                ["2", "REVIT02", "", "", "6", "7", "65", "Đạt", "Cũ 2"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(ResultHeaders,
                ["1", "REVIT01", "", "", "8", "9", "85", "Đạt", "Đã phúc khảo"]));
        review.EnsureSuccessStatusCode();
        var reviewed = await GetAdminResultRowsAsync(client, exam.Id);
        var first = reviewed.Single(row => row.GetProperty("studentCode").GetString() == "REVIT01");
        Assert.Equal("85", first.GetProperty("finalScore").GetString());
        Assert.Equal("Đã phúc khảo", first.GetProperty("note").GetString());
        Assert.Equal("65", reviewed.Single(row => row.GetProperty("studentCode").GetString() == "REVIT02")
            .GetProperty("finalScore").GetString());

        using var invalid = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(ResultHeaders,
                ["1", "REVIT01", "", "", "9", "9", "95", "Xuất sắc", "Không được lưu"],
                ["2", "REVIT03", "", "", "7", "8", "75", "Đạt", "Chưa có kết quả"]));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var afterInvalid = await GetAdminResultRowsAsync(client, exam.Id);
        var unchanged = afterInvalid.Single(row => row.GetProperty("studentCode").GetString() == "REVIT01");
        Assert.Equal("85", unchanged.GetProperty("finalScore").GetString());
        Assert.Equal("Đã phúc khảo", unchanged.GetProperty("note").GetString());
    }

    [Fact]
    public async Task It_standard_online_result_review_updates_existing_result()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "REVITO01", "REVITO02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItStandardOnline);

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(ResultHeaders,
                ["1", "REVITO01", "", "", "7", "8", "75", "Đạt", "Cũ"],
                ["2", "REVITO02", "", "", "6", "7", "65", "Đạt", "Giữ"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(ResultHeaders,
                ["1", "REVITO01", "", "", "9", "9", "90", "Đạt", "Phúc khảo online"]));
        review.EnsureSuccessStatusCode();

        var rows = await GetAdminResultRowsAsync(client, exam.Id);
        Assert.Equal("90", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVITO01")
            .GetProperty("finalScore").GetString());
        Assert.Equal("65", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVITO02")
            .GetProperty("finalScore").GetString());
    }

    [Fact]
    public async Task Language_standard_result_review_updates_existing_result()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "REVLAN01", "REVLAN02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguageStandard);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "Listening", "Reading", "Writing",
            "Speaking", "FinalScore", "Result", "Note"
        };

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "REVLAN01", "", "", "7", "7", "7", "7", "7", "Đạt (Bậc 3)", "Cũ"],
                ["2", "REVLAN02", "", "", "6", "6", "6", "6", "6", "Đạt (Bậc 2)", "Giữ"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(headers,
                ["1", "REVLAN01", "", "", "8", "8", "8", "8", "8", "Đạt (Bậc 3)", "Phúc khảo"]));
        review.EnsureSuccessStatusCode();

        var rows = await GetAdminResultRowsAsync(client, exam.Id);
        var reviewed = rows.Single(row => row.GetProperty("studentCode").GetString() == "REVLAN01");
        Assert.Equal("8", reviewed.GetProperty("listening").GetString());
        Assert.Equal("8", reviewed.GetProperty("finalScore").GetString());
        Assert.Equal("Phúc khảo", reviewed.GetProperty("note").GetString());
        Assert.Equal("6", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVLAN02")
            .GetProperty("finalScore").GetString());
    }

    [Fact]
    public async Task Language_standard_online_result_review_updates_existing_result()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "REVLANO1", "REVLANO2");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguageStandardOnline);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "Listening", "Reading", "Writing",
            "Speaking", "FinalScore", "Result", "Note"
        };

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "REVLANO1", "", "", "7", "7", "7", "7", "7", "Đạt (Bậc 3)", "Cũ"],
                ["2", "REVLANO2", "", "", "6", "6", "6", "6", "6", "Đạt (Bậc 2)", "Giữ"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(headers,
                ["1", "REVLANO1", "", "", "8.5", "8.5", "8.5", "8.5", "8.5", "Đạt (Bậc 3)", "Phúc khảo online"]));
        review.EnsureSuccessStatusCode();

        var rows = await GetAdminResultRowsAsync(client, exam.Id);
        Assert.Equal("8.5", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVLANO1")
            .GetProperty("finalScore").GetString());
        Assert.Equal("6", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVLANO2")
            .GetProperty("finalScore").GetString());
    }

    [Fact]
    public async Task Language_placement_result_review_updates_existing_result()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "REVPLA01", "REVPLA02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.LanguagePlacement);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "Listening", "Reading", "Writing",
            "Speaking", "FinalScore", "Result", "Note"
        };

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "REVPLA01", "", "", "5", "5", "5", "5", "5", "Đạt (Bậc 2)", "Cũ"],
                ["2", "REVPLA02", "", "", "4", "4", "4", "4", "4", "Không đạt", "Giữ"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(headers,
                ["1", "REVPLA01", "", "", "6.5", "6.5", "6.5", "6.5", "6.5", "Đạt (Bậc 3)", "Phúc khảo trình độ"]));
        review.EnsureSuccessStatusCode();

        var rows = await GetAdminResultRowsAsync(client, exam.Id);
        Assert.Equal("6.5", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVPLA01")
            .GetProperty("finalScore").GetString());
        Assert.Equal("4", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVPLA02")
            .GetProperty("finalScore").GetString());
    }

    [Fact]
    public async Task English_intensive_result_review_updates_existing_result()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        await SeedStudentsAsync(factory, "REVENG01", "REVENG02");
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.EnglishIntensive);
        var headers = new[]
        {
            "STT", "StudentCode", "LastName", "FirstName", "Cohort", "Attendance",
            "FinalScore", "Group", "Note"
        };

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "REVENG01", "", "", "K20", "8", "7", "01", "Cũ"],
                ["2", "REVENG02", "", "", "K20", "9", "6", "02", "Giữ"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(headers,
                ["1", "REVENG01", "", "", "K20", "10", "8.5", "03", "Phúc khảo"]));
        review.EnsureSuccessStatusCode();

        var rows = await GetAdminResultRowsAsync(client, exam.Id);
        var reviewed = rows.Single(row => row.GetProperty("studentCode").GetString() == "REVENG01");
        Assert.Equal("8.5", reviewed.GetProperty("finalScore").GetString());
        Assert.Equal("03", reviewed.GetProperty("group").GetString());
        Assert.Equal("6", rows.Single(row => row.GetProperty("studentCode").GetString() == "REVENG02")
            .GetProperty("finalScore").GetString());
    }

    [Fact]
    public async Task It_basic_certificate_result_review_updates_scores_without_changing_identity()
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        var exam = await CreateExamWithFormatAsync(factory, client, token, ExamDataFormat.ItBasicCertificate);
        var headers = new[]
        {
            "STT", "CandidateNumber", "IdentityNumber", "LastName", "FirstName", "DateOfBirth",
            "Gender", "Ethnicity", "BirthProvince", "MultipleChoiceScore", "PracticalScore",
            "Result", "Note"
        };

        using var initial = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReplaceAll",
            BuildItWorkbook(headers,
                ["1", "REVCC01", "001234567801", "Nguyễn Văn", "An", "01/01/2000", "Nam", "Kinh", "Hà Nội", "7", "8", "Đạt", "Cũ"],
                ["2", "REVCC02", "001234567802", "Trần", "Bình", "02/02/2000", "Nữ", "Kinh", "Hà Nội", "6", "7", "Đạt", "Giữ"]));
        initial.EnsureSuccessStatusCode();

        using var review = await PostExamImportAsync(
            client, token, exam.Id, "Results", "ReviewResults",
            BuildItWorkbook(headers,
                ["1", "REVCC01", "001234567801", "Tên bị đổi", "Sai", "03/03/2001", "Nữ", "Khác", "Khác", "9", "9", "Đạt", "Phúc khảo"]));
        review.EnsureSuccessStatusCode();

        var rows = await GetAdminResultRowsAsync(client, exam.Id);
        var reviewed = rows.Single(row => row.GetProperty("candidateNumber").GetString() == "REVCC01");
        Assert.Equal("9", reviewed.GetProperty("practicalScore").GetString());
        Assert.Equal("Nguyễn Văn", reviewed.GetProperty("lastName").GetString());
        Assert.Equal("01/01/2000", reviewed.GetProperty("dateOfBirth").GetString());
        Assert.Equal("001234567801", reviewed.GetProperty("identityNumber").GetString());
        Assert.Equal("7", rows.Single(row => row.GetProperty("candidateNumber").GetString() == "REVCC02")
            .GetProperty("practicalScore").GetString());
    }

    private static async Task<JsonElement[]> GetAdminResultRowsAsync(HttpClient client, int examId)
    {
        using var response = await client.GetAsync($"/Admin/Exams/{examId}/data?kind=Results&pageSize=50");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("items").EnumerateArray()
            .Select(row => row.Clone()).ToArray();
    }
}
