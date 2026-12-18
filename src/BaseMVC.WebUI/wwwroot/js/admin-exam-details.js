(() => {
  const root = document.querySelector("[data-exam-details]");
  if (!(root instanceof HTMLElement)) return;

  const adminApi = window.BaseAdmin;
  const $ = (selector) => root.querySelector(selector);
  const config = {
    summaryUrl: root.dataset.summaryUrl,
    dataUrl: root.dataset.dataUrl,
    importUrl: root.dataset.importUrl,
    templateUrl: root.dataset.templateUrl,
    editScheduleUrl: root.dataset.editScheduleUrl,
    statusUrl: root.dataset.statusUrl,
    canImport: root.dataset.canImport === "true",
    canEditSchedules: root.dataset.canEditSchedules === "true",
    canChangeStatus: root.dataset.canChangeStatus === "true",
  };
  const errorBanner = $("[data-details-error]");
  const scheduleEditModal = $("[data-schedule-edit-modal]");
  const scheduleEditFields = $("[data-schedule-edit-fields]");
  const scheduleEditError = $("[data-schedule-edit-error]");
  const scheduleEditSubmit = $("[data-schedule-edit-submit]");
  const scheduleEditCancel = $("[data-schedule-edit-cancel]");

  if (!adminApi || !(errorBanner instanceof HTMLElement) || !config.summaryUrl || !config.dataUrl ||
      (config.canEditSchedules && (!(scheduleEditModal instanceof HTMLDialogElement) ||
        !(scheduleEditFields instanceof HTMLElement) || !(scheduleEditError instanceof HTMLElement) ||
        !(scheduleEditSubmit instanceof HTMLButtonElement) || !(scheduleEditCancel instanceof HTMLButtonElement) ||
        !config.editScheduleUrl))) {
    throw new Error("Exam details configuration is incomplete.");
  }

  const { showError, hideError } = adminApi;
  const request = (url, options = {}) => adminApi.request(url, options, "#exam-details-antiforgery");
  let saveScheduleEdit;

  if (config.canEditSchedules) {
    scheduleEditCancel.addEventListener("click", () => scheduleEditModal.close());
    scheduleEditSubmit.addEventListener("click", async () => {
      if (typeof saveScheduleEdit !== "function") return;
      scheduleEditSubmit.disabled = true;
      scheduleEditSubmit.textContent = "Đang lưu...";
      hideError(scheduleEditError);
      try {
        await saveScheduleEdit();
        scheduleEditModal.close();
      } catch (error) {
        showError(scheduleEditError, error.message || "Không thể cập nhật lịch thi.");
      } finally {
        scheduleEditSubmit.disabled = false;
        scheduleEditSubmit.textContent = "Lưu lịch thi";
      }
    });
    scheduleEditModal.addEventListener("close", () => {
      saveScheduleEdit = null;
      scheduleEditFields.replaceChildren();
      hideError(scheduleEditError);
    });
  }

  const openScheduleEditor = (item, fields, onSaved) => {
    if (!config.canEditSchedules || !item.id) return;
    scheduleEditFields.replaceChildren();
    for (const field of fields) {
      const label = document.createElement("label");
      label.className = "form-control";
      const title = document.createElement("span");
      title.className = "label-text font-medium";
      title.textContent = field.label;
      const input = document.createElement("input");
      input.type = "text";
      input.className = "input input-bordered w-full";
      input.dataset.fieldKey = field.key;
      input.value = item[field.key] ?? "";
      label.append(title, input);
      scheduleEditFields.append(label);
    }

    saveScheduleEdit = async () => {
      const values = Object.fromEntries(
        [...scheduleEditFields.querySelectorAll("input[data-field-key]")]
          .map((input) => [input.dataset.fieldKey, input.value]),
      );
      const url = config.editScheduleUrl.replace(/\/0$/, `/${item.id}`);
      await request(url, { method: "PUT", body: JSON.stringify({ values }) });
      await onSaved();
    };
    scheduleEditModal.showModal();
  };

  const statusLabels = {
    NotStarted: "Chưa bắt đầu",
    RegistrationOpen: "Mở đăng ký",
    RegistrationCompleted: "Đã hoàn thành đăng ký",
    AwaitingSchedule: "Chờ xếp lịch thi",
    ScheduleArranged: "Đã xếp lịch thi",
    Taken: "Đã thi (Chờ kết quả)",
    ResultsEntered: "Đã nhập kết quả",
    Completed: "Hoàn thành",
  };

  const formatName = $("[data-format-name]");
  const formatHint = $("[data-format-hint]");
  const candidatesCard = $("[data-candidates-card]");
  const resultsCard = $("[data-results-card]");
  const candidatesTitle = $("[data-candidates-title]");
  if (!(formatName instanceof HTMLElement) || !(formatHint instanceof HTMLElement)) {
    throw new Error("Exam details configuration is incomplete.");
  }

  const studentNote = "Mã sinh viên phải có trong danh sách sinh viên; họ tên lấy từ danh sách sinh viên.";
  const formatInfo = {
    ItStandard: { label: "Chuẩn đầu ra Công nghệ thông tin", note: studentNote },
    LanguageStandard: { label: "Chuẩn đầu ra Ngoại ngữ", note: studentNote },
    LanguagePlacement: { label: "Kiểm tra trình độ Ngoại ngữ", note: studentNote },
    EnglishIntensive: { label: "Tiếng Anh tăng cường", note: `Chỉ hỗ trợ nhập kết quả thi (chưa có danh sách thi). ${studentNote}` },
    ItBasicCertificate: { label: "Chứng chỉ ứng dụng CNTT cơ bản", note: "Thí sinh thi độc lập, không liên kết danh sách sinh viên. Số CCCD và Số báo danh không được trùng nhau trong một kỳ thi." },
    ItMockOnline: { label: "Thi thử chuẩn đầu ra Công nghệ thông tin (Online)", note: "Nhập lịch thi thử từ Excel; mã sinh viên liên kết với danh sách sinh viên. Định dạng ngày: dd/mm/yyyy; thời gian đăng nhập được lưu nguyên văn." },
    LanguageMockOnline: { label: "Thi thử Chuẩn đầu ra Ngoại ngữ (Online)", note: "Nhập lịch thi thử từ Excel; mã sinh viên liên kết với danh sách sinh viên. Định dạng ngày: dd/mm/yyyy; thời gian đăng nhập được lưu nguyên văn." },
    ItStandardOnline: { label: "Chuẩn đầu ra Công nghệ thông tin (Online)", note: "Nhập lịch thi online từ Excel; mã sinh viên được liên kết với danh sách sinh viên. Thời gian đăng nhập được lưu nguyên văn." },
    LanguageStandardOnline: { label: "Chuẩn đầu ra Ngoại ngữ (Online)", note: "Nhập lịch thi online Nghe/Đọc/Viết và Nói từ Excel; mã sinh viên và họ tên được lấy từ danh sách sinh viên." },
  };
  const noFormatMessage = "Loại kỳ thi này chưa được gán định dạng dữ liệu. Vui lòng gán ở mục Loại kỳ thi để nhập và xem danh sách thi/kết quả thi.";
  // Định dạng được suy ra từ loại kỳ thi của kỳ thi; cập nhật mỗi lần tải summary.
  const state = { format: undefined, status: undefined, candidates: false, results: false, resultReview: false };
  const formatListeners = [];

  const loadSummary = async () => {
    try {
      const summary = await request(config.summaryUrl);
      $("[data-details-name]").textContent = summary.name;
      $("[data-details-type]").textContent = `Loại kỳ thi: ${summary.examTypeName}`;
      $("[data-details-status]").textContent = statusLabels[summary.status] ?? summary.status;
      const statusSelect = $("[data-status-select]");
      if (statusSelect instanceof HTMLSelectElement) statusSelect.value = summary.status;
      const supportsResults = summary.counts.some((count) => count.kind === "Results");
      const changed = state.format !== summary.dataFormat || state.status !== summary.status ||
        state.candidates !== summary.supportsCandidates || state.results !== supportsResults ||
        state.resultReview !== summary.supportsResultReview;
      state.format = summary.dataFormat;
      state.status = summary.status;
      state.candidates = summary.supportsCandidates;
      state.results = supportsResults;
      state.resultReview = summary.supportsResultReview;
      const info = formatInfo[state.format];
      formatName.textContent = info ? info.label : "Chưa gán định dạng";
      formatHint.textContent = info ? info.note : noFormatMessage;
      if (candidatesCard instanceof HTMLElement) candidatesCard.classList.toggle("hidden", !state.candidates);
      if (resultsCard instanceof HTMLElement) resultsCard.classList.toggle("hidden", !state.results);
      if (candidatesTitle instanceof HTMLElement) candidatesTitle.textContent = ["ItMockOnline", "LanguageMockOnline"].includes(state.format) ? "Lịch thi thử" : ["ItStandardOnline", "LanguageStandardOnline"].includes(state.format) ? "Lịch thi online" : "Danh sách thi";
      if (changed) for (const listener of formatListeners) listener();
      return summary;
    } catch (error) {
      showError(errorBanner, error.message || "Không thể tải thông tin kỳ thi.");
      return null;
    }
  };

  const createList = ({ prefix, kind }) => {
    const rows = $(`[data-${prefix}-rows]`);
    const head = $(`[data-${prefix}-head]`);
    const search = $(`[data-${prefix}-search]`);
    const total = $(`[data-${prefix}-total]`);
    const pageLabel = $(`[data-${prefix}-page]`);
    const previous = $(`[data-${prefix}-previous]`);
    const next = $(`[data-${prefix}-next]`);
    let page = 1;
    let totalPages = 0;
    let timer;
    let loadToken = 0;

    const render = (columns, items, editableFields = []) => {
      head.replaceChildren(...columns.map((column) => {
        const cell = document.createElement("th");
        cell.textContent = column.label;
        return cell;
      }), ...(config.canEditSchedules && editableFields.length > 0 ? [Object.assign(document.createElement("th"), { textContent: "Thao tác" })] : []));
      rows.replaceChildren();
      if (items.length === 0) {
        const row = document.createElement("tr");
        const cell = document.createElement("td");
        cell.colSpan = Math.max(columns.length, 1);
        cell.className = "py-8 text-center text-base-content/60";
        if (config.canEditSchedules && editableFields.length > 0) cell.colSpan += 1;
        cell.textContent = "Chưa có dữ liệu.";
        row.append(cell);
        rows.append(row);
        return;
      }
      for (const item of items) {
        const row = document.createElement("tr");
        for (const column of columns) {
          const cell = document.createElement("td");
          cell.textContent = item[column.key] ?? "";
          row.append(cell);
        }
        if (config.canEditSchedules && editableFields.length > 0) {
          const actionCell = document.createElement("td");
          const editButton = document.createElement("button");
          editButton.type = "button";
          editButton.className = "btn btn-xs btn-outline btn-primary";
          editButton.textContent = "Sửa";
          editButton.setAttribute("aria-label", `Sửa lịch thi của ${item.studentCode ?? item.identityNumber ?? "thí sinh"}`);
          editButton.addEventListener("click", () => openScheduleEditor(item, editableFields, load));
          actionCell.append(editButton);
          row.append(actionCell);
        }
        rows.append(row);
      }
    };

    const load = async () => {
      if (!state.format || (kind === "Candidates" && !state.candidates) || (kind === "Results" && !state.results)) {
        rows.replaceChildren();
        head.replaceChildren();
        total.textContent = "";
        return;
      }
      hideError(errorBanner);
      const token = ++loadToken;
      const query = new URL(config.dataUrl, window.location.origin);
      query.searchParams.set("kind", kind);
      query.searchParams.set("page", String(page));
      query.searchParams.set("pageSize", "10");
      if (search.value.trim()) query.searchParams.set("search", search.value.trim());
      try {
        const data = await request(`${query.pathname}${query.search}`);
        if (token !== loadToken) return;
        page = data.page;
        totalPages = data.totalPages;
        total.textContent = `(${data.totalCount})`;
        pageLabel.textContent = `Trang ${data.page} / ${Math.max(data.totalPages, 1)}`;
        previous.disabled = data.page <= 1;
        next.disabled = data.page >= data.totalPages;
        render(data.columns, data.items, data.editableFields ?? []);
      } catch (error) {
        if (token === loadToken) showError(errorBanner, error.message || "Không thể tải dữ liệu.");
      }
    };

    search.addEventListener("input", () => {
      clearTimeout(timer);
      timer = setTimeout(() => {
        page = 1;
        load();
      }, 300);
    });
    previous.addEventListener("click", () => {
      if (page > 1) {
        page -= 1;
        load();
      }
    });
    next.addEventListener("click", () => {
      if (page < totalPages) {
        page += 1;
        load();
      }
    });

    return { load, reset: () => { page = 1; return load(); } };
  };

  const candidates = createList({ prefix: "candidates", kind: "Candidates" });
  const results = createList({ prefix: "results", kind: "Results" });

  if (config.canImport && config.importUrl && config.templateUrl) {
    const kind = $("[data-import-kind]");
    const mode = $("[data-import-mode]");
    const file = $("[data-import-file]");
    const submit = $("[data-import-submit]");
    const template = $("[data-import-template]");
    const hint = $("[data-import-hint]");
    const validUntilField = $("[data-valid-until-field]");
    const validUntil = $("[data-valid-until]");
    const importError = $("[data-import-error]");
    const summary = $("[data-import-summary]");
    const errorList = $("[data-import-errors]");
    let isImporting = false;

    const updateHint = () => {
      const candidateOption = kind.querySelector('option[value="Candidates"]');
      const resultOption = kind.querySelector('option[value="Results"]');
      if (candidateOption instanceof HTMLOptionElement) {
        candidateOption.disabled = !state.candidates;
        candidateOption.textContent = ["ItMockOnline", "LanguageMockOnline"].includes(state.format) ? "Lịch thi thử" : ["ItStandardOnline", "LanguageStandardOnline"].includes(state.format) ? "Lịch thi online" : "Danh sách thi";
      }
      if (resultOption instanceof HTMLOptionElement) resultOption.disabled = !state.results;
      if (kind.value === "Candidates" && !state.candidates && state.results) kind.value = "Results";
      if (kind.value === "Results" && !state.results && state.candidates) kind.value = "Candidates";
      const isScheduleUpdate = kind.value === "Candidates" && state.status === "ScheduleArranged";
      const isResultReview = kind.value === "Results" && state.status === "ResultsEntered" && state.resultReview;
      const upsertOption = mode.querySelector('option[value="UpsertSchedule"]');
      const reviewOption = mode.querySelector('option[value="ReviewResults"]');
      const replaceOption = mode.querySelector('option[value="ReplaceAll"]');
      const addOption = mode.querySelector('option[value="AddOnly"]');
      if (upsertOption instanceof HTMLOptionElement) {
        upsertOption.disabled = !isScheduleUpdate;
        upsertOption.textContent = "Cập nhật lịch thi theo file và thêm thí sinh mới";
      }
      if (replaceOption instanceof HTMLOptionElement) replaceOption.disabled = isScheduleUpdate;
      if (addOption instanceof HTMLOptionElement) addOption.disabled = isScheduleUpdate;
      if (reviewOption instanceof HTMLOptionElement) {
        reviewOption.disabled = !isResultReview;
        reviewOption.textContent = "Nhập kết quả phúc khảo";
      }
      if (replaceOption instanceof HTMLOptionElement) replaceOption.disabled = isScheduleUpdate || isResultReview;
      if (addOption instanceof HTMLOptionElement) addOption.disabled = isScheduleUpdate || isResultReview;
      if (upsertOption instanceof HTMLOptionElement) upsertOption.disabled = !isScheduleUpdate;
      if (isScheduleUpdate) mode.value = "UpsertSchedule";
      else if (isResultReview) mode.value = "ReviewResults";
      else if (mode.value === "UpsertSchedule" || mode.value === "ReviewResults") mode.value = "ReplaceAll";
      const needsValidUntil = kind.value === "Results" && ["ItStandard", "ItStandardOnline", "LanguageStandard", "LanguageStandardOnline"].includes(state.format);
      if (validUntilField instanceof HTMLElement) validUntilField.classList.toggle("hidden", !needsValidUntil);
      hint.textContent = kind.value === "Candidates"
        ? ["ItMockOnline", "LanguageMockOnline"].includes(state.format)
          ? "Lịch thi thử được nhập khi kỳ thi ở trạng thái “Chưa bắt đầu”, “Mở đăng ký”, “Đã hoàn thành đăng ký” hoặc “Chờ xếp lịch thi”; sau khi nhập kỳ thi chuyển sang “Đã xếp lịch thi”."
          : state.format === "ItStandardOnline"
            ? "Lịch thi online được nhập khi kỳ thi ở trạng thái “Chưa bắt đầu”, “Mở đăng ký”, “Đã hoàn thành đăng ký” hoặc “Chờ xếp lịch thi”; sau khi nhập kỳ thi chuyển sang “Đã xếp lịch thi”."
          : state.format === "LanguageStandardOnline"
            ? "Lịch thi online được nhập khi kỳ thi ở trạng thái “Chưa bắt đầu”, “Mở đăng ký”, “Đã hoàn thành đăng ký” hoặc “Chờ xếp lịch thi”; sau khi nhập kỳ thi chuyển sang “Đã xếp lịch thi”."
          : "Danh sách thi nhập được khi kỳ thi ở trạng thái “Chưa bắt đầu”, “Mở đăng ký”, “Đã hoàn thành đăng ký” hoặc “Chờ xếp lịch thi”; sau khi nhập kỳ thi chuyển sang “Đã xếp lịch thi”."
        : "Kết quả thi nhập được khi kỳ thi ở trạng thái từ “Chưa bắt đầu” đến “Đã thi (Chờ kết quả)”; sau khi nhập kỳ thi chuyển sang “Đã nhập kết quả”.";
      if (isScheduleUpdate) {
        hint.textContent += " Các dòng trong file sẽ cập nhật lịch thi hiện có hoặc thêm thí sinh mới; dữ liệu không có trong file được giữ nguyên.";
      }
      if (isResultReview) {
        hint.textContent = "Kết quả phúc khảo chỉ cập nhật các thí sinh đã có kết quả thi. Nếu một dòng không hợp lệ, toàn bộ file sẽ bị hủy và các kết quả khác không thay đổi.";
      }
      template.href = `${config.templateUrl}?kind=${encodeURIComponent(kind.value)}`;
      template.classList.toggle("hidden", !state.format);
      const candidatesAllowed = state.status !== undefined && [
        "NotStarted", "RegistrationOpen", "RegistrationCompleted", "AwaitingSchedule", "ScheduleArranged"
      ].includes(state.status);
      const resultsAllowed = state.status !== undefined &&
        (state.status !== "ResultsEntered" ? !["Completed"].includes(state.status) : state.resultReview);
      submit.disabled = isImporting || !state.format ||
        (kind.value === "Candidates" ? !state.candidates || !candidatesAllowed : !state.results || !resultsAllowed);
    };
    kind.addEventListener("change", updateHint);
    formatListeners.push(() => {
      if (!state.candidates && state.results) kind.value = "Results";
      else if (state.candidates) kind.value = "Candidates";
      updateHint();
    });
    updateHint();

    submit.addEventListener("click", async () => {
      if (isImporting) return;
      hideError(importError);
      summary.classList.add("hidden");
      errorList.replaceChildren();

      const selected = file.files?.[0];
      if (!selected) {
        showError(importError, "Vui lòng chọn file Excel (.xlsx).");
        return;
      }

      isImporting = true;
      submit.disabled = true;
      try {
        const body = new FormData();
        body.append("file", selected);
        body.append("kind", kind.value);
        body.append("mode", mode.value);
        if (validUntil instanceof HTMLInputElement && validUntil.value) body.append("validUntil", validUntil.value);
        const result = await request(config.importUrl, { method: "POST", body });
        summary.textContent = `Đã import ${result.importedCount}/${result.totalRows} dòng; ${result.errors.length} dòng lỗi.`;
        summary.classList.remove("hidden");
        for (const rowError of result.errors) {
          const item = document.createElement("li");
          item.textContent = `Dòng ${rowError.row}: ${rowError.message}`;
          errorList.append(item);
        }
        file.value = "";
        if (result.importedCount > 0) {
          await Promise.all([loadSummary(), candidates.reset(), results.reset()]);
        }
      } catch (error) {
        showError(importError, error.message || "Không thể import file.");
      } finally {
        isImporting = false;
        updateHint();
      }
    });
  }

  const statusSelect = $("[data-status-select]");
  const statusSubmit = $("[data-status-submit]");
  const statusError = $("[data-status-error]");
  if (config.canChangeStatus && config.statusUrl && statusSelect instanceof HTMLSelectElement && statusSubmit instanceof HTMLButtonElement && statusError instanceof HTMLElement) {
    statusSubmit.addEventListener("click", async () => {
      hideError(statusError);
      statusSubmit.disabled = true;
      try {
        await request(config.statusUrl, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ status: statusSelect.value }),
        });
        await loadSummary();
      } catch (error) {
        showError(statusError, error.message || "Không thể chuyển trạng thái kỳ thi.");
      } finally {
        statusSubmit.disabled = false;
      }
    });
  }

  formatListeners.push(() => {
    candidates.reset();
    results.reset();
  });

  loadSummary();
})();
