using System.Text.Json;
using System.Net.Http.Json;
using BaseMVC.Application.Exams;
using BaseMVC.Domain.Exams;
using BaseMVC.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BaseMVC.Infrastructure.Tests.WebUI;

public sealed partial class UserManagementEndpointTests
{
    public static TheoryData<string, string, string> StandardResultValidityCases => new()
    {
        { "ItStandard", "Đạt", "Không đạt" },
        { "ItStandardOnline", "Đạt", "Không đạt" },
        { "LanguageStandard", "Đạt (Bậc 3)", "Đạt (Bậc 2)" },
        { "LanguageStandardOnline", "Đạt (Bậc 3)", "Đạt (Bậc 2)" }
    };

    [Theory]
    [MemberData(nameof(StandardResultValidityCases))]
    public async Task Standard_result_validity_is_only_displayed_for_passing_results(
        string formatName, string passingResult, string failingResult)
    {
        using var factory = new UserManagementWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await SignInAsync(client, factory.SuperAdminEmail, factory.SuperAdminPassword);
        var token = await GetAntiforgeryTokenAsync(client);
        var codePrefix = formatName switch
        {
            "ItStandard" => "ITS",
            "ItStandardOnline" => "ITSO",
            "LanguageStandard" => "LNS",
            "LanguageStandardOnline" => "LNSO",
            _ => throw new ArgumentOutOfRangeException(nameof(formatName))
        };
        var passingStudent = $"{codePrefix}PASS";
        var failingStudent = $"{codePrefix}FAIL";
        await SeedStudentsAsync(factory, passingStudent, failingStudent);
        var birthDate = new DateOnly(2005, 1, 1);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var students = await db.Students
                .Where(student => student.StudentCode == passingStudent || student.StudentCode == failingStudent)
                .ToListAsync();
            foreach (var student in students)
                student.DateOfBirth = birthDate;
            await db.SaveChangesAsync();
        }

        var format = Enum.Parse<ExamDataFormat>(formatName);
        var exam = await CreateExamWithFormatAsync(factory, client, token, format);
        var isIt = format is ExamDataFormat.ItStandard or ExamDataFormat.ItStandardOnline;
        var headers = isIt
            ? ResultHeaders
            : new[] { "STT", "StudentCode", "LastName", "FirstName", "Listening", "Reading", "Writing", "Speaking", "FinalScore", "Result", "Note" };
        var passingRow = isIt
            ? new[] { "1", passingStudent, "", "", "7", "8", "75", passingResult, "" }
            : new[] { "1", passingStudent, "", "", "7", "7", "7", "7", "7", passingResult, "" };
        var failingRow = isIt
            ? new[] { "2", failingStudent, "", "", "5", "5", "50", failingResult, "" }
            : new[] { "2", failingStudent, "", "", "5", "5", "5", "5", "5", failingResult, "" };

        using var imported = await PostExamImportAsync(
            client,
            token,
            exam.Id,
            "Results",
            "ReplaceAll",
            BuildItWorkbook(headers, passingRow, failingRow));
        imported.EnsureSuccessStatusCode();
        var importResult = await imported.Content.ReadFromJsonAsync<ExamImportResultDto>();
        Assert.True(
            importResult!.ImportedCount == 2,
            string.Join("; ", importResult.Errors.Select(error => $"{error.Row}: {error.Message}")));

        using var adminResponse = await client.GetAsync($"/Admin/Exams/{exam.Id}/data?kind=Results&pageSize=10");
        adminResponse.EnsureSuccessStatusCode();
        using var adminJson = JsonDocument.Parse(await adminResponse.Content.ReadAsStringAsync());
        var adminRows = adminJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.NotNull(adminRows.Single(row => row.GetProperty("studentCode").GetString() == passingStudent)
            .GetProperty("validUntil").GetString());
        Assert.True(adminRows.Single(row => row.GetProperty("studentCode").GetString() == failingStudent)
            .GetProperty("validUntil").ValueKind is JsonValueKind.Null);

        await using var lookupScope = factory.Services.CreateAsyncScope();
        var lookupService = lookupScope.ServiceProvider.GetRequiredService<IPublicExamLookupService>();
        var passingLookup = await lookupService.LookupAsync(
            exam.ExamTypeId, PublicExamLookupKind.Results, passingStudent, birthDate, CancellationToken.None);
        var failingLookup = await lookupService.LookupAsync(
            exam.ExamTypeId, PublicExamLookupKind.Results, failingStudent, birthDate, CancellationToken.None);
        Assert.NotNull(Assert.Single(passingLookup!.Items).Values["validUntil"]);
        Assert.Null(Assert.Single(failingLookup!.Items).Values["validUntil"]);
    }
}
