> [!WARNING]
> **Beta: noch nicht für den Einsatz gedacht.** Bitte testet das Programm bei Diensten und Übungen. Es gibt keine Garantie, dass es fehlerfrei läuft oder dass die Zahlen stimmen.
>
> **Das Programm ist aktuell nur für Ostfriesland und die Nordsee gemacht.** An der Nordsee rechnet es bisher nur den Dollard und die Emsmündung bis Borkum. An anderen Gewässern hilft es nicht.

# Gewässer-Drift

Suchhilfe für die Drohnengruppe: Wo treibt eine Person oder ein Gegenstand jetzt, und wo sucht die Drohne zuerst? Für die Kanäle in Ostfriesland, die Ems, den Dollard und die Emsmündung bis Borkum.

**Beta, in Erprobung.** An einer echten Drift ist noch nichts geprüft. Kanäle, Häfen, Tideems mit Leda und Jümme, Dollard und Emsmündung rechnen. Die übrige Küste fehlt noch, dort nennt das Programm nur Leitstelle und Seenotleitung.

1. Auf der Karte antippen, wo zuletzt gesehen
2. Uhrzeit und wer oder was
3. Das Programm zeigt, was zuerst und was danach abgesucht wird, bis zur nächsten Schleuse, und wie weit die Drohne von welchem Startplatz aus kommt

- [Rechenweg und Regeln](docs/RECHENWEG.md)
- [Grundlagen: Daten, Zahlen, Quellen](docs/GRUNDLAGEN.md)

> **Nur eine erste Einschätzung.** Das Programm ersetzt keine Suchplanung der Leitstelle oder der Seenotleitung (MRCC Bremen). Deren Suchgebiet gilt immer.

## Installieren
Am einfachsten mit [drohnen-programme](https://github.com/denni95112/drohnen-programme): Dort wählst du aus, welche der vier Programme auf dem Rechner laufen sollen. Es richtet sie als Dienst ein und kümmert sich um Updates.

Von Hand geht es auch: Paket unter „Releases“ laden, entpacken, `LIESMICH.txt` lesen. Danach im Browser `http://<Rechner>:5090` öffnen, ein Passwort festlegen und unter „Einstellungen“ Adresse und Key von UAV-BOS eintragen.

## Für Entwickler
.NET SDK 10 und Node ab 22.

```sh
cd web && npm ci && npm run build && cd ..          # Oberfläche nach src/WaterDrift.Server/wwwroot
dotnet run --project src/WaterDrift.Server -- --demo    # Vorführung mit erfundenem Wind und erfundener Drohne: http://localhost:5090
dotnet test                                         # Rechnung und Server mit nachgebautem UAV-BOS
node tests/ui/ui.js                                 # Oberfläche im Browser prüfen (Playwright)
cd web && npm run dev                               # Oberfläche mit sofortiger Aktualisierung
```

`src/WaterDrift.Server/Search.cs` hält die laufende Suche, gerechnet wird in `src/WaterDrift.Core` (Kanäle, Tide, offenes Wasser).

**Neue Version:** Nummer in `Directory.Build.props` erhöhen, Abschnitt mit „Neu“, „Geändert“, „Behoben“ in `CHANGELOG.md` ergänzen (steht auch im Programm und im Release), dann `git tag 0.2.0-beta.2` und den Tag pushen. GitHub testet, baut die Pakete und legt das Release an, mit `-beta` im Namen als Vorabversion.

**Keine echten Einsatzdaten einchecken** und keine in Fehlermeldungen schreiben: Positionen, Namen und Zugänge bleiben außerhalb.

## Aufbau
| Ordner | Inhalt |
|---|---|
| `src/WaterDrift.Core` | Rechnung und deutsche Texte, Kanalnetz aus OpenStreetMap (`gewaesser.json`) |
| `src/WaterDrift.Server` | Server, Schnittstelle, Verbindung zu UAV-BOS und Windvorhersage |
| `src/FlightTime.Core` | Rechenkern der Flugzeit-Kalkulation, unverändert (`tools/kern-uebernehmen.sh`) |
| `web/` | Seiten in Vue 3 |
| `tools/gewaesser` | holt und baut das Kanalnetz |
| `tests/` | `dotnet test`, Oberfläche mit `node tests/ui/ui.js` |

Gewässer und Küste: © OpenStreetMap-Mitwirkende, [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). Wasserstände und Strömungsvorhersage: Bundesamt für Seeschifffahrt und Hydrographie (BSH), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/deed.de). Gezeitenstromatlas: BSH, [dl-de/by-2-0](https://www.govdata.de/dl-de/by-2-0), verändert. Wind: Deutscher Wetterdienst über [Open-Meteo](https://open-meteo.com) (nur nichtkommerziell kostenlos).

## Die anderen Programme
- [Drohnen Flugzeit Kalkulation](https://github.com/denni95112/drohnen-flugzeit-kalkulation): Wann muss die Drohne umkehren? Akku, Wind und Umkehrgrenze live auf der Karte
- [Abgesucht-Karte](https://github.com/denni95112/abgesucht-karte): Was haben die Kameras der Drohnen schon gesehen, und wo ist noch eine Lücke?
- [Land-Suche](https://github.com/denni95112/land-suche): Wo wird eine vermisste Person an Land zuerst gesucht, und welche Busse und Bahnen kann sie genommen haben?

## Lizenz
[MIT](LICENSE). Fremde Bestandteile stehen in [LIZENZEN.txt](packaging/LIZENZEN.txt), Datenquellen weiter oben.
