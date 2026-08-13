using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Application.Results;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.Editor;

public sealed partial class NativeWebEditorGateway
{
    private void StartPageLoad(PageContent page, DocumentSnapshot snapshot, int generation)
        => _transfer.StartPageLoad(page, snapshot, generation);

    private Task InitializeReadyEditorAsync()
        => _transfer.InitializeReadyEditorAsync();

    private Task SendInsertionAsync(EditorPendingInsertion insertion)
        => _transfer.SendInsertionAsync(insertion);
}
