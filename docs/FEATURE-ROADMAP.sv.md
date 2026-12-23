# Featureplan för Claudexor Windows

Planeringsunderlag baserat på läst Windowskod och den lokala originalklienten.
Status nedan är kodgranskad, inte verifierad mot en körande daemon.

## Levererat i detta steg

- **Lägesval:** Ask, Plan och Agent kan väljas i composern. Plan/Agent öppnar
  projektväljaren när ett nytt utkast saknar projekt. Lägesändringar på befintliga
  trådar skickas som lägesval per tur; återöppning återställer motorns standard.
  Daemonens PATCH-kontrakt stöder inte sparat lägesbyte.
- **PROJ-01, delvis:** **Add project…** registrerar en befintlig katalog via
  `POST /v2/projects` och väljer projektet direkt för utkastet. Lokal mappväljare
  och manuell värdsökväg stöds. Befintliga trådar behåller sitt projekt.
  Skapa katalog/Git-repo, relink, projektborttagning och byte av workspace återstår.
- **NAV-01, delvis:** aktiva och arkiverade trådar kan filtreras på projektets
  rotsökväg samt skapad/uppdaterad tid: idag, senaste 7 eller 30 dagar, eller
  alla datum. Sortering är fallande på valt datumfält. Filtren gäller inlästa
  trådar och sparas inte vid omstart. Titel-/innehållssökning, mappar och export
  återstår.
- **Verifiering:** Release-build, 27 HTTP-kontrakttester samt 82 WPF-/exekverings-
  och konto-fixturekontroller passerade. Projektregistreringens payload, headers,
  idempotensnyckel och svar valideras i kontrakttest. Filter testas för datum,
  tomma resultat och identiska mappnamn med olika rötter. Regressionstester täcker
  dold nyskapad tråd med output/Stop, lägesval utan PATCH, återställningens
  tidsstämpel, inkrementell sortering och bevarat utkast vid listuppdatering.
  Riktigt daemonprov av
  projektregistrering och lägesbyte återstår; detta stänger inte FLOW-01:s
  strukturerade agentfrågor eller godkänn/implementera-plan-flöde.

## Utgångsläge och referens

Windowsklienten har daemonanslutning, trådar, sändning/stopp, återanslutande
run-SSE, kontoregistrering/inloggning, kontoval, kvotvisning och återställbar
trådhantering. Det är en fungerande grund, men flera vyer är fortfarande skal.

Originalklienten finns i `.upstream/claudexor/apps/macos`, med SwiftUI i
`ClaudexorApp` och transport/modeller i `ClaudexorKit`. Referensen är version
3.22.0, commit `11123517b029e2907e4f69c6dbb9d35adc8bfdc2`.
Även `../claudexor` finns lokalt. Publikt repo:
https://github.com/razzant/claudexor

Den publika huvudgrenen har gått vidare. Portera mot den fastlagda referensen
och kontrollera varje kontrakt mot installerad daemon innan nyare funktioner tas in.
`PORTING.md` beskriver portningen, men innehåller äldre luckor som delvis redan
är stängda, exempelvis kvoter och API-nyckelinmatning i harness-setup.

## Prioriterad backlog

P0 = blockerar ett tillförlitligt arbetsflöde. P1 = nästa produktsteg.
P2 = därefter. Storlek S/M/L är relativ komplexitet, inte ett tidslöfte.

| ID | Prio | Feature och omfattning | Klar när | Storlek |
| --- | --- | --- | --- | --- |
| REL-01 | P0 | Återhämtning vid misslyckad snapshot, frånkoppling och omstart; global journalsynk för trådar ändrade utanför fönstret | Lista och aktiv tråd konvergerar till daemonens läge utan att öppnas om; inga dubbla turer | L |
| DRAFT-01 | P0 | Utkast per tråd och ny konversation; persistenta textutkast och användarpreferenser | Text överlever trådbyte och omstart; misslyckad sändning behåller innehållet | M |
| ATT-01 | P1 | Filväljare, bildinklistring, drag-and-drop, bilagechips, ta bort och bildförhandsvisning | En kompatibel bilaga kan väljas, laddas upp och användas av en riktig tur | L |
| DICT-01 | P1 | Lokal diktering med mikrofonval, start/stopp, avbryt och insättning i utkast | Svenskt tal blir redigerbar text utan automatisk sändning | L |
| FLOW-01 | P0 | Strukturerade agentfrågor, svar och planåtgärder enligt daemonens kontrakt | En tur som väntar på användaren går att fortsätta från klienten | L |
| WORK-01 | P1 | Riktiga Changes, diffar, Artifacts och Evidence | Användaren kan granska faktisk output, öppna och spara tillåtna artefakter | L |
| WORK-02 | P1 | Review/apply enligt motorns stödda arbetsflöde | Ändringar kan granskas och appliceras med synligt resultat och felhantering | L |
| PROJ-01 | P1 | **Delvis levererat:** registrering och projektval; hantering/workspace återstår | Nytt projekt kan användas utan separat CLI-arbete; värdens sökvägar respekteras | M |
| OPT-01 | P1 | Modell-/effortkatalog, fulla lägesspecifika alternativ, best-of-bredd och sticky harnesspool | UI visar stödda val och skickar korrekt kontrakt för valt läge | L |
| SET-01 | P1 | Läsa och skriva routing, budget och harnessstandarder | Omstart visar sparade servervärden; valideringsfel lämnar UI konsekvent | L |
| ACC-01 | P2 | Kontoborttagning, policy för automatisk växling, återstående setup-paritet | Kontots livscykel och routingpolicy går att hantera från appen | M |
| CHAT-01 | P1 | Markdown med tabeller/länkar, kopiering av svar/kod och bildvisning | Vanliga agentsvar är läsbara och kopierbara; stora svar blockerar inte UI | M |
| NAV-01 | P2 | **Delvis levererat:** projekt-/datumfilter; sökning, mappar och export återstår | En äldre tråd går att hitta och exportera; lokalt sökindex införs bara vid behov | M |
| WIN-01 | P1 | Tangentbordsflöde, fokus, skärmläsarstöd, DPI och mikrofonfel | Kärnflöden fungerar utan mus och på vanlig Windows-skalning | M |
| DIST-01 | P1 | Installation, beroendekontroll, diagnostik och versionsinformation | Ren Windowsinstallation kan starta klient och ansluta enligt dokumentationen | L |
| CAP-01 | P2 | Skärmbild/region som bilaga | Fångad bild kan granskas och tas bort före sändning | M |
| TERM-01 | P2 | Terminal/remote-arbetsflöde där motorn stöder det | Värd, arbetskatalog och körstatus är tydliga | L |

Sökning/export, paketering och diktering är produktförslag. De är inte här
klassade som verifierade saknade originalfunktioner. Ingen dikteringsimplementation
hittades i de genomsökta Swift-filerna.

## ATT-01: konkret implementationsspår

Originalkällor under macOS-referensen:

- `ClaudexorKit/.../GatewayClient+Attachments.swift`: uppladdningskontrakt.
- `ClaudexorApp/.../ComposerAttachments.swift`: val och presentation.
- `ComposerAttachmentStaging.swift`: förberedelse och publicering till rätt utkast.
- `ComposerAttachmentAdmission.swift`: stöd per harness, MIME, bytegräns och antal.
- `AppModel+Attachments.swift` och `ComposerSubmission.swift`: koppling till sändning.
- `ComposerAttachment*Tests.swift`: beteenden att överföra till C#-kontrakttester.

Föreslagen Windowskod:

1. `Claudexor.Client/Attachments.cs`: typade resursreferenser och stöddeklarationer.
2. `GatewayClient.Attachments.cs`: `POST /v2/uploads`, `PUT /v2/uploads/{id}/bytes`,
   `POST /v2/uploads/{id}/finalize`, inklusive förväntad SHA-256 enligt originalet.
3. Utöka turpayloaden med `attachments: [{ resourceId: ... }]`.
4. Separat composer-/utkaststate med fixerad måltråd och anslutningsidentitet under
   förberedelse och sändning. Ett trådbyte får aldrig omdirigera uppladdningen.
5. WPF-kontroller för filval, inklistring, drop, chips, förhandsvisning och status.

Tillåt endast kombinationer som motorn deklarerar. Lova inte generellt PDF-, ljud-
eller dokumentstöd innan aktuella harnessmanifest kontrollerats. Auto och explicit
harnesspool måste följa originalets skilda antagningsregler. Lägg begränsningar
före dyra filinläsningar, stöd avbryt och behåll utkastet efter uppladdningsfel.
En lokal Windowsfil laddas upp som bytes även om daemonen kör i WSL eller på annan värd.

Verifiering: kontrakt för hela uploadkedjan, fel i varje steg, inkompatibel harness,
storleks-/antalgränser, trådbyte under uppladdning och riktig sändning med bild.

## DICT-01: Whisper och KB-Whisper

KB-Whisper är en svensk modellfamilj från Kungliga biblioteket, inte en separat
mikrofonfunktion. Appen behöver ljudinspelning, inferensmotor och modellhantering.

Förslag: en gemensam dikteringsfunktion med utbytbar modell. Utvärdera
KB-Whisper small för svenska och en flerspråkig Whispermodell för blandad
svenska/engelska. Välj standard först efter ett lokalt jämförande prov.

Referenser:

- Modell och licens: https://huggingface.co/KBLab/kb-whisper-small
- Kandidat för lokal Windowsinferens: https://github.com/ggml-org/whisper.cpp

Teknisk förstudie ska verifiera modellformat/konvertering, kompatibilitet med vald
runtime, CPU-latens, minne och paketering. KB-modellens publicering bevisar inte
att valfri .NET-wrapper laddar den direkt. Alternativ runtime kan provas om
modellstödet eller distributionen blir enklare; bind inte UI till ett bibliotek.

Föreslagen uppdelning:

- `IAudioCapture`: mikrofonval och tidsbegränsad inspelning.
- `ISpeechTranscriber`: modell, språk, ljud och CancellationToken till text.
- `DictationController`: Idle → Recording → Transcribing → Completed/Error.
- `SpeechModelStore`: explicit modellhämtning, version, lagringsplats och borttagning.
- Composerintegration som fångar utkastets identitet och infogningsposition.

Första versionen använder start/stopp, inte löpande realtidstranskribering.
Mikrofonindikator och avbryt är alltid tillgängliga. Texten hamnar i rätt utkast
och granskas före Send. Ett trådbyte eller en avbruten operation får inte infoga
text i en annan konversation. Modellhämtning har synlig storlek/progress;
ljud behandlas lokalt och sparas inte som historik som standard.

Acceptansprov: egen svensk diktering med engelska kodtermer, tystnad, saknad
mikrofon, ändrad mikrofon, avbryt, trådbyte och utebliven modell. Mät tid till
text och minnesåtgång på målmaskinen. Inga prestandalöften innan provet körts.

## Föreslagen byggordning

1. Säkra utkast/sändning och återhämtning där de berör nästa steg.
2. Leverera ATT-01 från filval till riktig tur; förbättra svarspresentation samtidigt.
3. Gör ett avgränsat Whisper/KB-Whisper-prov och leverera DICT-01.
4. Stäng blockerande agentfrågor/planflöden och komplettera global synk.
5. Koppla workspace, projekt och därefter fulla modell-/inställningsflöden.
6. Slutför Windowsacceptans och paketering; fortsätt med P2-funktioner.

Varje leverans kräver relevanta HTTP-/state-tester, repoets `scripts/verify.ps1`
och ett dokumenterat liveprov av det ändrade flödet. Befintliga fixturetester
räcker inte för att hävda att riktiga bilagor eller mikrofoner fungerar.

Nästa konkreta implementation: ATT-01:s transport och capabilityvalidering,
följt av WPF-flödet. Dikteringsprovet kan göras oberoende av daemonuppladdningen.
