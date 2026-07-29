# Architettura di MERD

MERD è un editor di documenti, non un'applicazione WPF con logica sparsa nei code-behind. Le dipendenze puntano verso il dominio:

```text
MERD.Wpf -> MERD.Presentation -> MERD.Application -> MERD.Domain
MERD.Infrastructure -----------------------------> MERD.Application / Domain
MERD.ImportExport -------------------------------> MERD.Application / Domain
```

## Responsabilità

- **MERD.Domain**: documento, nodi, blocchi, stili, asset e invarianti. Nessun riferimento UI o filesystem.
- **MERD.Application**: sessione, casi d'uso, struttura, salvataggio, import/export e contratti di piattaforma.
- **MERD.Infrastructure**: formato `.merd`, ZIP/JSON, checksum, scrittura atomica, backup e autosave.
- **MERD.ImportExport**: import Markdown/DOCX ed export Markdown/PDF.
- **MERD.Presentation**: ViewModel e gateway astratto dell'editor.
- **MERD.Wpf**: XAML, `RichTextBox`, `FlowDocument`, dialoghi Windows, rendering matematico e controlli visuali.

## Regole

1. `MERD.Domain` non usa mai `System.Windows`.
2. Il file ufficiale è il modello JSON; `FlowDocument` è una proiezione di sessione.
3. Gli asset sono binari separati e referenziati tramite GUID.
4. Ogni salvataggio è atomico e può creare un `.bak`.
5. Importatori ed esportatori lavorano sul modello di dominio.
6. Il composition root è `App.xaml.cs`.
7. Le astrazioni esistono solo ai confini reali: storage, UI, import/export, clock, math rendering.

## Limiti intenzionali dell'MVP

- Le pagine sono tele logiche A4; WPF non offre un editor multipagina continuo identico a Word.
- Le immagini sono blocchi ridimensionabili, non ancora flottanti con text wrapping.
- Il DOCX è importato in modo conservativo; documenti Word complessi possono perdere dettagli di layout.
- Il PDF preserva testo, immagini, formule e disegni, ma non ogni dettaglio tipografico di Word.
