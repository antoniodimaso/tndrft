# Formato `.merd` v1

Un file `.merd` è un archivio ZIP standard con questa struttura:

```text
manifest.json
document.json
assets/<guid>.<estensione>
```

`manifest.json` contiene identificatore, versione, checksum SHA-256 e descrittori degli asset. `document.json` contiene esclusivamente il modello documentale neutrale. I dati binari non sono incorporati in Base64.

## Proprietà di sicurezza e robustezza

- limite pacchetto: 512 MiB;
- limite asset: 100 MiB;
- limite voci ZIP: 10.000;
- limite manifest: 1 MiB;
- limite modello JSON: 128 MiB;
- rifiuto di percorsi assoluti o contenenti `..`;
- verifica SHA-256 di ogni asset;
- JSON con profondità massima 128;
- salvataggio su file temporaneo e sostituzione atomica;
- backup opzionale `<documento>.merd.bak`.

## Evoluzione

`MerdDocument.CurrentFormatVersion` identifica la versione corrente. Le future migrazioni devono essere implementate nel modulo Infrastructure prima della validazione del dominio.
