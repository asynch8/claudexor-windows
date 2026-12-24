using System.Collections.ObjectModel;
using Claudexor.Client;

namespace Claudexor.Windows.Presentation;

/// <summary>Captured when preparation starts; it may publish only into the same composer generation, thread and engine connection.</summary>
public sealed record AttachmentLease(int Generation, ThreadRow? Target, object? Connection, CancellationToken Token);

public sealed partial class WorkspaceModel
{
    public ObservableCollection<AttachmentChip> Attachments { get; } = [];
    public bool HasAttachments => Attachments.Count > 0;
    /// <summary>Supplied by the window: current pool and harness manifests. Preview has no engine to admit against.</summary>
    public Func<AttachmentContext> AttachmentContextSource { get; set; } = () => new(false, [], "Attachments need a connected engine. Restart without -Preview.");
    public AttachmentContext AttachmentContext => AttachmentContextSource();

    private int attachmentGeneration, preparingAttachments;
    private CancellationTokenSource attachmentOperations = new();
    public bool PreparingAttachments => preparingAttachments > 0;
    public bool CanAttach => Ready && !Submitting && AttachmentContext.FilesAllowed;
    public string AttachHelp => AttachmentContext.Help;

    private string? attachmentNotice;
    /// <summary>Skipped sources and cancellation. Cleared when a new preparation starts or the composer changes.</summary>
    public string? AttachmentNotice { get => attachmentNotice; set { Set(ref attachmentNotice, value); Notify(nameof(AttachmentMessage)); Notify(nameof(HasAttachmentMessage)); } }

    public AttachmentPoolAdmission AttachmentAdmission
    {
        get { var context = AttachmentContext; return Client.AttachmentAdmission.Resolve(context.ExplicitPool, AttachmentDescriptors, context.Lanes); }
    }
    public AttachmentDescriptor[] AttachmentDescriptors => [.. Attachments.Select(a => a.Attachment.Descriptor)];

    /// <summary>The single reason Send is unavailable because of attachments, shared by the button and Ctrl+Enter.</summary>
    public string? AttachmentBlocker => PreparingAttachments ? "Wait for attachment preparation to finish or cancel it."
        : HasAttachments && AttachmentContext.Unavailable is { } unavailable ? unavailable
        : HasAttachments && AttachmentAdmission is { CanSend: false } refused ? refused.Message ?? "Change the harness pool or remove incompatible attachments."
        : null;
    public string? AttachmentMessage => string.Join("\n", new[]
    {
        AttachmentNotice,
        AttachmentBlocker ?? (HasAttachments && AttachmentAdmission is { Outcome: "degraded" } degraded ? degraded.Message : null)
    }.Where(m => !string.IsNullOrEmpty(m))) is { Length: > 0 } message ? message : null;
    public bool HasAttachmentMessage => AttachmentMessage is not null;

    public AttachmentLease BeginAttachments(object? connection)
    {
        preparingAttachments++; AttachmentNotice = null; RefreshAttachments();
        return new(attachmentGeneration, Selected, connection, attachmentOperations.Token);
    }

    public bool OwnsAttachments(AttachmentLease lease, object? connection) =>
        lease.Generation == attachmentGeneration && ReferenceEquals(lease.Target, Selected) && ReferenceEquals(lease.Connection, connection);

    /// <summary>Re-admits against live attachments, so parallel pickers, pastes and drops cannot exceed a count limit.</summary>
    public void FinishAttachments(AttachmentLease lease, AttachmentStagingResult? staged, object? connection)
    {
        // A cancelled generation already reset the counter; any other finished lease releases its slot.
        if (lease.Generation != attachmentGeneration) return;
        preparingAttachments--;
        if (staged is not null && OwnsAttachments(lease, connection))
        {
            var context = AttachmentContext;
            var publication = AttachmentStager.Revalidate(staged, AttachmentDescriptors, context.ExplicitPool, context.Lanes);
            foreach (var attachment in publication.Attachments) Attachments.Add(new(attachment));
            if (publication.Notice is { } notice) AttachmentNotice = AttachmentNotice is null ? notice : AttachmentNotice + "\n" + notice;
        }
        RefreshAttachments();
    }

    /// <summary>Invalidates every in-flight preparation; late results are discarded rather than published.</summary>
    public void CancelAttachments(string? notice = null)
    {
        attachmentGeneration++;
        attachmentOperations.Cancel(); attachmentOperations.Dispose(); attachmentOperations = new();
        preparingAttachments = 0;
        AttachmentNotice = notice;
        RefreshAttachments();
    }

    public void ClearAttachments() { CancelAttachments(); Attachments.Clear(); }

    public void RefreshAttachments()
    {
        Notify(nameof(HasAttachments)); Notify(nameof(PreparingAttachments)); Notify(nameof(CanAttach)); Notify(nameof(AttachHelp));
        Notify(nameof(AttachmentBlocker)); Notify(nameof(AttachmentMessage)); Notify(nameof(HasAttachmentMessage)); Notify(nameof(CanSend));
    }
}
