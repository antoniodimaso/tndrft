# MERD

**Minimal Editor for Rich Documents** — editor locale, minimale e modulare per Windows.

> No bullshit. Just documents.

## Stato del progetto

Questa consegna è un **MVP 0.1 sorgente completo**. Contiene soluzione Visual Studio, moduli applicativi, test, script Windows, workflow CI e un documento dimostrativo. Non contiene binari compilati: la compilazione WPF richiede Windows e il .NET Desktop SDK.

## Funzionalità incluse

- UI WPF classica e leggera, senza ribbon, WebView, backend o database;
- foglio logico A4 bianco su sfondo grigio scuro, con zoom;
- capitoli, sottocapitoli e pagine in un albero laterale;
- grassetto, corsivo, sottolineato, barrato, font, dimensione, colore, evidenziazione, allineamento e liste;
- ruoli di paragrafo: titolo, heading, citazione, codice e didascalia;
- immagini come blocchi ridimensionabili, allineabili e dotati di didascalia;
- formule LaTeX tramite `$$formula$$` e blocco modificabile;
- box da disegno libero vettoriale e ridimensionabile basato su `InkCanvas`;
- formato `.merd`: modello JSON neutrale + asset in un archivio ZIP;
- scrittura atomica, backup `.bak`, checksum SHA-256, limiti anti-zip-bomb e autosave;
- importazione Markdown e DOCX;
- esportazione Markdown e PDF;
- drag-and-drop di `.merd`, Markdown, DOCX e immagini;
- architettura a dipendenze dirette verso il dominio;
- unit test e GitHub Actions su Windows.

## Architettura

```text
MERD.Wpf ────────┐
MERD.Presentation├──> MERD.Application ──> MERD.Domain
MERD.Infrastructure ───────────────────────>│
MERD.ImportExport ─────────────────────────>│
```

- `MERD.Domain`: documento, nodi, blocchi, stili, asset e invarianti;
- `MERD.Application`: sessione e casi d’uso;
- `MERD.Infrastructure`: formato `.merd`, autosave e filesystem;
- `MERD.ImportExport`: Markdown, DOCX e PDF;
- `MERD.Presentation`: ViewModel e gateway astratto dell’editor;
- `MERD.Wpf`: XAML, `RichTextBox`, `FlowDocument` e servizi Windows.

`FlowDocument` è una proiezione grafica della sessione. La fonte ufficiale persistita è il modello del dominio, quindi WPF non attraversa il confine dei moduli centrali.

## Compilazione su Windows

Requisiti:

- Windows 10 o Windows 11;
- .NET 10 SDK; il repository è fissato tramite `global.json`;
- workload **.NET desktop development** nell’IDE, oppure PowerShell.

Da PowerShell:

```powershell
.\build.ps1
.\run.ps1
```

Per creare un eseguibile self-contained singolo:

```powershell
.\publish.ps1 -Runtime win-x64
```

Output:

```text
artifacts\publish\win-x64\MERD.exe
```

In alternativa, apri `MERD.sln`, imposta `MERD.Wpf` come progetto di avvio e premi `F5`.

## Documento dimostrativo

Apri `samples\Benvenuto.merd` per vedere testo formattato, struttura, formula e disegno vettoriale. Il file può anche essere rinominato in `.zip` e ispezionato manualmente.

## Validazione

```powershell
python .\tools\validate_project.py
```

La validazione statica controlla struttura C#, XML/XAML, JSON, riferimenti tra progetti e pacchetto dimostrativo. `build.ps1` esegue poi restore, compilazione e unit test reali. Consulta `VALIDATION.md` per i limiti dell’ambiente in cui è stato generato il progetto.

## Limiti intenzionali dell’MVP

- Le pagine sono tele logiche A4; non è ancora presente un layout multipagina continuo identico a Word.
- Le immagini sono blocchi nel flusso, non oggetti flottanti con text wrapping.
- L’import DOCX è conservativo: macro, forme, revisioni, campi e layout complessi possono essere semplificati.
- Il PDF conserva contenuto, formule, immagini e disegni, ma non promette equivalenza pixel-perfect con Word.

## Dipendenze principali

- CommunityToolkit.Mvvm;
- Microsoft Open XML SDK;
- WpfMath;
- QuestPDF;
- Microsoft.Extensions.Hosting;
- xUnit.

QuestPDF è inizializzato con Community License, adeguata al progetto personale. Prima di distribuire MERD in altri contesti va verificata l’idoneità della licenza applicabile.
