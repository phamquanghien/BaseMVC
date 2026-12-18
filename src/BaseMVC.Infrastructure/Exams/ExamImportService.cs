using BaseMVC.Application.Exams;
using BaseMVC.Domain.Exams;
using BaseMVC.Infrastructure.Auditing;
using BaseMVC.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace BaseMVC.Infrastructure.Exams;

public sealed class ExamImportService(ApplicationDbContext dbContext, IAuditLogWriter auditLogWriter) : IExamImportService
{
    public const int MaxDataRows = 10000;
    private const string ExamNotFoundMessage = "Không tìm thấy kỳ thi.";
    private const string NoFormatMessage = "Loại kỳ thi của kỳ thi này chưa được gán định dạng dữ liệu. Vui lòng gán định dạng ở mục Loại kỳ thi trước.";
    private const string UnsupportedMessage = "Định dạng dữ liệu của loại kỳ thi này không hỗ trợ loại dữ liệu đã chọn.";

    public async Task<ExamDataOutcome<byte[]>> BuildTemplateAsync(int examId, ExamImportKind kind, CancellationToken cancellationToken)
    {
        var resolved = await ResolveSpecAsync(examId, kind, cancellationToken);
        return resolved.Spec is null
            ? new ExamDataOutcome<byte[]>(resolved.StatusCode, Error: resolved.Error)
            : ExamDataOutcome<byte[]>.Success(resolved.Spec.BuildTemplate());
    }

    private async Task<(IExamDataSpec? Spec, int StatusCode, string? Error)> ResolveSpecAsync(
        int examId, ExamImportKind kind, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(kind)) return (null, 400, UnsupportedMessage);
        var row = await dbContext.Exams.AsNoTracking()
            .Where(item => item.Id == examId)
            .Select(item => new { Format = item.ExamType!.DataFormat })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null) return (null, 404, ExamNotFoundMessage);
        if (row.Format is null) return (null, 409, NoFormatMessage);
        var spec = ExamDataSpecs.Find(row.Format.Value, kind);
        return spec is null ? (null, 400, UnsupportedMessage) : (spec, 200, null);
    }

    public async Task<ExamImportOutcome> ImportAsync(
        int examId, ExamImportKind kind, ExamImportMode mode,
        Stream content, DateOnly? validUntil, string? actorUserId, CancellationToken cancellationToken)
    {
        var resolved = await ResolveSpecAsync(examId, kind, cancellationToken);
        if (resolved.Spec is null) return new ExamImportOutcome(resolved.StatusCode, Error: resolved.Error);
        var spec = resolved.Spec;

        var exam = await dbContext.Exams.FirstOrDefaultAsync(item => item.Id == examId, cancellationToken);
        if (exam is null) return ExamImportOutcome.NotFound(ExamNotFoundMessage);

        if (kind == ExamImportKind.Candidates)
        {
            if (exam.Status == ExamStatus.ScheduleArranged)
            {
                if (!spec.SupportsScheduleUpload)
                    return ExamImportOutcome.Conflict("Định dạng kỳ thi này chưa hỗ trợ cập nhật lịch thi từ Excel.");
                if (mode != ExamImportMode.UpsertSchedule)
                    return ExamImportOutcome.Conflict("Kỳ thi đã xếp lịch. Vui lòng dùng chế độ \"Cập nhật lịch thi từ Excel\".");
                if (!await CanEditScheduleAsync(exam, cancellationToken))
                    return ExamImportOutcome.Conflict("Không thể sửa lịch thi sau khi đã nhập kết quả thi.");
            }
            else if (exam.Status <= ExamStatus.AwaitingSchedule)
            {
                if (mode == ExamImportMode.UpsertSchedule)
                    return ExamImportOutcome.Conflict("Chỉ được cập nhật lịch thi từ Excel khi kỳ thi ở trạng thái \"Đã xếp lịch thi\".");
            }
            else
            {
                return ExamImportOutcome.Conflict("Chỉ được nhập danh sách thi khi kỳ thi ở trạng thái \"Chưa bắt đầu\", \"Mở đăng ký\", \"Đã hoàn thành đăng ký\" hoặc \"Chờ xếp lịch thi\"; hoặc cập nhật lịch thi khi đã xếp lịch.");
            }
        }
        if (mode == ExamImportMode.UpsertSchedule && kind != ExamImportKind.Candidates)
            return ExamImportOutcome.BadRequest("Chế độ cập nhật lịch thi chỉ áp dụng cho danh sách thi.");
        if (mode == ExamImportMode.ReviewResults)
        {
            if (kind != ExamImportKind.Results)
                return ExamImportOutcome.BadRequest("Chế độ phúc khảo chỉ áp dụng cho kết quả thi.");
            if (exam.Status != ExamStatus.ResultsEntered)
                return ExamImportOutcome.Conflict("Chỉ được nhập kết quả phúc khảo khi kỳ thi ở trạng thái \"Đã nhập kết quả\".");
            if (!spec.SupportsResultReview)
                return ExamImportOutcome.Conflict("Kỳ thi này chưa hỗ trợ nhập kết quả phúc khảo.");
        }
        else if (kind == ExamImportKind.Results && exam.Status > ExamStatus.Taken)
        {
            return ExamImportOutcome.Conflict("Chỉ được nhập kết quả thi khi kỳ thi ở trạng thái \"Chưa bắt đầu\", \"Mở đăng ký\", \"Đã hoàn thành đăng ký\", \"Chờ xếp lịch thi\", \"Đã xếp lịch thi\" hoặc \"Đã thi (Chờ kết quả)\".");
        }

        IXLWorksheet worksheet;
        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(content);
            worksheet = workbook.Worksheets.First();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ExamImportOutcome.BadRequest("Không thể đọc file. Vui lòng dùng file Excel (.xlsx) hợp lệ.");
        }

        using (workbook)
        {
            var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
            if (lastRow - 1 > MaxDataRows)
                return ExamImportOutcome.BadRequest($"File chỉ được chứa tối đa {MaxDataRows} dòng dữ liệu.");

            var isStandardResult = kind == ExamImportKind.Results &&
                (spec.Format == ExamDataFormat.ItStandard || spec.Format == ExamDataFormat.ItStandardOnline ||
                    spec.Format == ExamDataFormat.LanguageStandard || spec.Format == ExamDataFormat.LanguageStandardOnline);
            DateOnly? effectiveDate = isStandardResult ? validUntil ?? DateOnly.FromDateTime(DateTime.Today).AddYears(5) : null;
            var outcome = await spec.ImportAsync(dbContext, exam, mode, worksheet, lastRow, effectiveDate, actorUserId, cancellationToken);
            if (outcome.StatusCode == 200 && outcome.Result!.ImportedCount > 0)
            {
                await auditLogWriter.WriteAsync(
                    kind == ExamImportKind.Candidates ? AuditEventType.ExamCandidatesImported : AuditEventType.ExamResultsImported,
                    AuditOutcome.Succeeded, actorUserId, cancellationToken: cancellationToken);
            }

            return outcome;
        }
    }

    public async Task<ExamSummaryDto?> GetSummaryAsync(int examId, CancellationToken cancellationToken)
    {
        var exam = await dbContext.Exams.AsNoTracking()
            .Where(item => item.Id == examId)
            .Select(item => new { item.Id, item.Name, item.ExamTypeId, TypeName = item.ExamType!.Name, item.Status, Format = item.ExamType!.DataFormat })
            .FirstOrDefaultAsync(cancellationToken);
        if (exam is null) return null;

        var counts = new List<ExamDataCount>();
        foreach (var spec in ExamDataSpecs.Specs.Where(spec => spec.Format == exam.Format))
            counts.Add(new ExamDataCount(spec.Format.ToString(), spec.Kind.ToString(), await spec.CountAsync(dbContext, examId, cancellationToken)));
        var supportsCandidates = exam.Format is { } format && ExamDataSpecs.Find(format, ExamImportKind.Candidates) is not null;
        var supportsResultReview = exam.Format is { } resultFormat &&
            ExamDataSpecs.Find(resultFormat, ExamImportKind.Results)?.SupportsResultReview == true;
        return new ExamSummaryDto(
            exam.Id, exam.Name, exam.ExamTypeId, exam.TypeName, exam.Status.ToString(),
            exam.Format?.ToString(), supportsCandidates, supportsResultReview, counts);
    }

    public async Task<ExamDataOutcome<ExamDataPage>> SearchDataAsync(
        int examId, ExamImportKind kind, string? search, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolveSpecAsync(examId, kind, cancellationToken);
        if (resolved.Spec is null) return new ExamDataOutcome<ExamDataPage>(resolved.StatusCode, Error: resolved.Error);
        var data = await resolved.Spec.SearchAsync(dbContext, examId, search, page, pageSize, cancellationToken);
        if (kind == ExamImportKind.Candidates)
        {
            var exam = await dbContext.Exams.FirstOrDefaultAsync(item => item.Id == examId, cancellationToken);
            if (exam is null) return new ExamDataOutcome<ExamDataPage>(404, Error: ExamNotFoundMessage);
            if (!resolved.Spec.SupportsScheduleEditing || !await CanEditScheduleAsync(exam, cancellationToken))
                data = data with { EditableFields = [] };
        }
        return ExamDataOutcome<ExamDataPage>.Success(data);
    }

    public async Task<ExamDataOutcome<bool>> UpdateScheduleAsync(
        int examId, int recordId, IReadOnlyDictionary<string, string?> values, string? actorUserId,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolveSpecAsync(examId, ExamImportKind.Candidates, cancellationToken);
        if (resolved.Spec is null)
            return new ExamDataOutcome<bool>(resolved.StatusCode, Error: resolved.Error);
        var exam = await dbContext.Exams.FirstOrDefaultAsync(item => item.Id == examId, cancellationToken);
        if (exam is null)
            return ExamDataOutcome<bool>.NotFound(ExamNotFoundMessage);
        if (!resolved.Spec.SupportsScheduleEditing || exam.Status != ExamStatus.ScheduleArranged)
            return ExamDataOutcome<bool>.Conflict("Chỉ được sửa lịch thi khi kỳ thi ở trạng thái \"Đã xếp lịch thi\" và chưa nhập kết quả.");
        if (!await CanEditScheduleAsync(exam, cancellationToken))
            return ExamDataOutcome<bool>.Conflict("Không thể sửa lịch thi sau khi đã nhập kết quả thi.");
        return await resolved.Spec.UpdateScheduleAsync(
            dbContext, examId, recordId, values, actorUserId, cancellationToken);
    }

    private async Task<bool> CanEditScheduleAsync(Exam exam, CancellationToken cancellationToken)
    {
        if (exam.Status != ExamStatus.ScheduleArranged) return false;
        if (exam.ExamTypeId == 0) return false;

        var format = await dbContext.ExamTypes.AsNoTracking()
            .Where(item => item.Id == exam.ExamTypeId)
            .Select(item => item.DataFormat)
            .SingleOrDefaultAsync(cancellationToken);
        if (format is null) return false;
        var resultSpec = ExamDataSpecs.Find(format.Value, ExamImportKind.Results);
        return resultSpec is null || await resultSpec.CountAsync(dbContext, exam.Id, cancellationToken) == 0;
    }
}
