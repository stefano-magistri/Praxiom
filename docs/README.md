# <img src="../Praxiom.App/wwwroot/praxiom-mark.png" width="36" height="36" alt=""> Praxiom V2 · Guida rapida

[Prova la demo interattiva](https://stefano-magistri.github.io/Praxiom/) con dati di fantasia. Non inserire dati clinici reali. La demo si apre sulle **Terapie precompilate** e simula la stampa con **Anteprima stampa**. Nell’app installata la pagina iniziale è **Pazienti** e **Stampa** genera un PDF.

## Menu e tema

- **Computer** — Seleziona la freccia sul bordo del menu laterale per passare dalle voci complete alle sole icone e viceversa.
- **Telefono** — Seleziona il pulsante a tre linee accanto al titolo. Per chiudere il menu usa la X o premi **Esc**.
- **Tema** — In fondo al menu o in **Impostazioni → Aspetto**, scegli **Sistema** per seguire il dispositivo, **Chiaro** o **Scuro**. Il browser ricorda la scelta. Nel menu ridotto usa l’icona del monitor, del sole o della luna.

| Menu esteso · Chiaro | Menu ridotto · Scuro |
| --- | --- |
| ![Elenco Pazienti con menu esteso](../Praxiom.App/wwwroot/guide/patients-list.png) | ![Elenco Pazienti con menu ridotto](screenshots/patients-compact.png) |

## Dalla scheda al PDF

1. Apri **Pazienti** e cerca per nome o cognome. Per registrare un paziente scegli [Nuovo Paziente](../Praxiom.App/wwwroot/guide/new-patient.png) e poi **Salva**.
2. Nella [scheda](../Praxiom.App/wwwroot/guide/patient-detail.png) consulta lo storico. Usa **Mostra dettagli** per i recapiti e [Modifica](../Praxiom.App/wwwroot/guide/edit-patient.png) per correggere i dati.
3. Scegli [Scrivi terapia](../Praxiom.App/wwwroot/guide/new-therapy.png). Scrivi il testo o seleziona un modello in **Precompilato**. Se hai già scritto qualcosa, **Aggiungi** conserva il testo e **Sostituisci** lo rimpiazza.
4. **Salva** riporta alla scheda. **Stampa** salva la terapia e apre il [PDF](../Praxiom.App/wwwroot/guide/print-view.png) in una nuova scheda. Per ristampare usa **Stampa** nello storico.

In **Terapie** trovi le [Terapie precompilate](screenshots/templates.png). Scegli [Nuova Terapia](../Praxiom.App/wwwroot/guide/add-template.png) per creare un modello o [Modifica](../Praxiom.App/wwwroot/guide/edit-template.png) per aggiornare il testo. In [Impostazioni](../Praxiom.App/wwwroot/guide/settings-screen.png) puoi modificare i dati dello studio e il piè di pagina del PDF.

## Materiali di riferimento

- [Demo con menu laterale](Praxiom-sidebar-demo.html) — sorgente della demo pubblica. Per provarla nel browser usa il collegamento in cima alla pagina.
- [Prototipo originale](Praxiom-prototype.html) — riferimento storico con barra superiore. La pagina Design system è riservata alla progettazione.
- [Scelte tecniche per l’editor](wysiwyg-prototype.md).

Per aggiornare le schermate dell’app, usa una copia temporanea del database dimostrativo come nei [test Playwright](../Praxiom.E2E/README.md). Inserisci solo dati di esempio, acquisisci la finestra a 1440 × 1000 pixel in PNG e mantieni i nomi dei file. Controlla le immagini in **Guida** e nel [README principale](../README.md).
