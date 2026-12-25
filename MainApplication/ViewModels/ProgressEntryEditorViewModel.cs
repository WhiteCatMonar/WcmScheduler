using MainApplication.ViewModels.Core;
using SchedulerCore.Domain;
using SchedulerCore.Models.SaveData;
using System.Globalization;
using System.Windows.Input;

namespace MainApplication.ViewModels;

public enum PendingEntryChoice { ContinueEditing, Record, Discard }

public sealed class ProgressEntryEditorViewModel : ViewModelBase
{
    private const string DateFormat = "yyyy/MM/dd HH:mm:ss zzz";
    private readonly Guid entryId = Guid.NewGuid();
    private string percent = "";
    private string evidence = "";
    private string remaining = "";
    private string verifiedAt = DateTimeOffset.Now.ToString(DateFormat, CultureInfo.InvariantCulture);
    private string? error;
    private bool closed;
    private Action? returnToTask;
    private bool resumed;

    public ICommand BackCommand { get; }
    public bool CanGoBack => returnToTask != null;
    public string ReturnNotice => resumed ? "入力中の記録を表示しています。対象を確認してください。" : "";

    internal void SetReturn(Action back, bool resume)
    {
        returnToTask = back;
        resumed = resume;
        OnPropertyChangedA(nameof(CanGoBack));
        OnPropertyChangedA(nameof(ReturnNotice));
    }

    internal void ClearReturn()
    {
        returnToTask = null;
        resumed = false;
        OnPropertyChangedA(nameof(CanGoBack));
        OnPropertyChangedA(nameof(ReturnNotice));
    }

    private void GoBack()
    {
        var back = returnToTask;
        ClearReturn();
        back?.Invoke();
    }

    private readonly string initialTime;
    private string target;
    private bool requiresReview;
    public string Target { get => target; private set => SetProperty(ref target, value); }
    public bool HasInput => Percent.Length != 0 || Evidence.Length != 0 || Remaining.Length != 0 || VerifiedAt != initialTime;
    public bool RequiresReview { get => requiresReview; private set => SetProperty(ref requiresReview, value); }
    public ICommand ReviewCommand { get; }

    internal void InvalidateTarget()
    {
        RequiresReview = true;
        Error = "対象が更新されました。同じIDのタスクを再選択し、内容を確認してください。";
    }

    public string Percent { get => percent; set => SetProperty(ref percent, value); }
    public string Evidence { get => evidence; set => SetProperty(ref evidence, value); }
    public string Remaining { get => remaining; set => SetProperty(ref remaining, value); }
    public string VerifiedAt { get => verifiedAt; set => SetProperty(ref verifiedAt, value); }
    public string? PercentError { get; private set; }
    public string? EvidenceError { get; private set; }
    public string? RemainingError { get; private set; }
    public string? VerifiedAtError { get; private set; }
    public string? Error { get => error; private set => SetProperty(ref error, value); }
    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }

    internal ProgressEntryEditorViewModel(string target, Func<ProgressEntry, string?> submit,
        Func<string?> reselect, Action close)
    {
        this.target = target;
        initialTime = verifiedAt;
        ReviewCommand = new RelayCommand(() =>
        {
            if (closed || !RequiresReview) return;
            var current = reselect();
            if (current == null)
            {
                Error = "元のタスクが見つかりません。入力内容は保持しています。";
                return;
            }
            Target = current;
            RequiresReview = false;
            Error = null;
        });

        void Finish()
        {
            if (closed) return;
            closed = true;
            close();
            GoBack();
        }

        BackCommand = new RelayCommand(GoBack, () => !closed && CanGoBack);
        CancelCommand = new RelayCommand(Finish);
        ConfirmCommand = new RelayCommand(() =>
        {
            if (closed || RequiresReview) return;
            Error = null;
            var entry = Validate();
            if (entry == null) return;
            var failure = submit(entry);
            if (RequiresReview) return;
            if (failure == null) Finish();
            else Error = failure;
        }, () => !closed && !RequiresReview);
    }

    private ProgressEntry? Validate()
    {
        int? value = int.TryParse(Percent.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        DateTimeOffset? time = DateTimeOffset.TryParseExact(VerifiedAt.Trim(), DateFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
        var errors = ProgressRules.Check(value, Evidence, Remaining, time, DateTimeOffset.UtcNow);
        PercentError = errors.HasFlag(ProgressErrors.Percent) ? "0～100 の整数を入力してください。" : null;
        EvidenceError = errors.HasFlag(ProgressErrors.Evidence) ? "確認した結果を入力してください。" : null;
        RemainingError = errors.HasFlag(ProgressErrors.Remaining) ? "100% 未満の場合は残件が必要です。" : null;
        VerifiedAtError = errors.HasFlag(ProgressErrors.VerifiedAt)
            ? "現在以前の日時を例の形式で入力してください。" : null;
        OnPropertyChangedA(nameof(PercentError));
        OnPropertyChangedA(nameof(EvidenceError));
        OnPropertyChangedA(nameof(RemainingError));
        OnPropertyChangedA(nameof(VerifiedAtError));
        return errors == ProgressErrors.None
            ? new(entryId, n, Evidence.Trim(), date, Remaining.Trim(), ProgressEntry.Gui)
            : null;
    }
}
