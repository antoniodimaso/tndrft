## Avvio rapido

Il metodo più semplice è eseguire:

```bat
run.cmd
```

Lo script avvia il progetto WPF tramite `dotnet run`.

In alternativa:

```powershell
dotnet run --project .\\src\\MERD.Wpf\\MERD.Wpf.csproj
```

## Build del progetto

Dalla cartella principale del repository:

```powershell
dotnet restore MERD.sln
dotnet build MERD.sln -c Release
```

Gli output intermedi della build vengono generati nelle cartelle `bin` e `obj` dei singoli progetti. Queste cartelle non devono essere versionate.

## Generazione dell'eseguibile `.exe`

Per creare una pubblicazione Windows x64 self-contained e in file singolo, esegui:

```bat
publish.cmd
```

Il file risultante viene scritto in:

```text
artifacts\\publish\\win-x64\\MERD.exe
```

La pubblicazione è **self-contained**: sul computer di destinazione non è necessario installare separatamente il runtime .NET.

Comando equivalente eseguito manualmente:

```powershell
dotnet publish .\\src\\MERD.Wpf\\MERD.Wpf.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o .\\artifacts\\publish\\win-x64
```

Per Windows ARM64:

```bat
publish.cmd win-arm64
```

L'output sarà disponibile in:

```text
artifacts\\publish\\win-arm64\\MERD.exe
```

## Utilizzo con Visual Studio

1. Apri `MERD.sln`.
2. Imposta `MERD.Wpf` come progetto di avvio.
3. Premi `F5` per eseguire con debugger oppure `Ctrl+F5` per eseguire senza debugger.
4. Usa la configurazione `Release` quando vuoi produrre una build distribuibile.

## Struttura del codice

```text
src/
├── MERD.Domain          Modello e regole del documento
├── MERD.Application     Casi d'uso e contratti applicativi
├── MERD.Infrastructure  Formato .merd, filesystem, autosave e backup
├── MERD.ImportExport    Importazione ed esportazione Markdown, DOCX e PDF
├── MERD.Presentation    ViewModel e stato di presentazione
└── MERD.Wpf             Interfaccia, rendering e controlli WPF
```

Solo `MERD.Wpf` dipende direttamente da WPF. Il dominio, la logica applicativa, la persistenza e l'import/export rimangono separati in moduli con responsabilità specifiche.

## Funzionalità attuali

* interfaccia WPF classica e leggera;
* foglio A4 su sfondo grigio scuro;
* capitoli, sottocapitoli e pagine;
* formattazione rich text;
* immagini ridimensionabili;
* formule LaTeX tramite marcatori `$$`;
* box per il disegno libero;
* formato proprietario `.merd` basato su JSON, asset e archivio ZIP;
* autosave e backup;
* importazione Markdown e DOCX;
* esportazione Markdown e PDF.

## File da non versionare

Il `.gitignore` del repository conserva soltanto sorgenti, configurazione di build, risorse necessarie e questo README. Sono esclusi, tra gli altri:

* `bin/` e `obj/`;
* `.vs/`;
* `artifacts/`;
* documenti personali `.merd`;
* autosave, log, cache e file temporanei;
* impostazioni locali degli editor.

