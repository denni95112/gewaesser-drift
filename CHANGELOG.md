# Änderungen

## 0.2.0-beta.1 (30.12.2026)

Erste Version auf GitHub, als Beta zum Erproben mit mehreren Einheiten.

### Neu

- **Updates:** Unter „Einstellungen“ steht, ob es eine neue Version gibt. Installiert wird nur auf Klick, und nicht, solange eine Suche läuft. Vorher werden die Daten gesichert, und startet die neue Version nicht, läuft die vorige weiter
- Installieren mit [drohnen-programme](https://github.com/denni95112/drohnen-programme): alle vier Programme zur Auswahl
- Pakete auch für gewöhnliche Linux-Rechner (x64)
- „Über die App“ mit Autor, Kontakt und Lizenz, und dieses Changelog im Programm

## 0.1.1 (29.12.2026)

### Geändert

- Das Suchgebiet liegt in UAV-BOS auf einer eigenen Ebene „Gewässer-Drift“ und lässt sich dort mit einem Klick ausblenden. Kennt UAV-BOS die Ebene nicht, wird wie bisher gezeichnet

### Behoben

- Ist der Wind zu stark für die Suche, steht das jetzt da. Bisher stand dort „Der Akku reicht nicht“

Weiterhin in Erprobung und noch nicht auf einem echten Raspberry Pi oder im Flug geprüft.

## 0.1.0 (25.12.2026)

Erste Version für **Kanäle und Häfen, die Tideems von Papenburg bis Emden mit Leda und Jümme, den Dollard und die Emsmündung bis Borkum**. **Erprobung: nur eine erste Einschätzung, kein amtliches Suchgebiet.**

### Neu

- Stelle auf der Karte antippen, Uhrzeit und Art angeben: Das Programm zeigt, was zuerst und was danach abgesucht wird
- Kanäle: bis zur nächsten Schleuse, mit dem Ufer, zu dem der Wind drückt, und Warnung vor Sog an Sielen und Schöpfwerken
- Tideems: Strecke mit Uhrzeit, Richtung und Kenterzeit. Tidezeiten vom BSH, sechs Tage im Voraus gespeichert
- Dollard und Emsmündung: Fläche und Uferstücke aus zwei Quellen des BSH, dem Gezeitenstromatlas und der Strömungsvorhersage. Zuerst kommt, was je Flugminute am meisten bringt, auch ein Uferstück. Ab zwei bis drei Stunden ist die Fläche zu groß für eine Drohne, dann bleiben Ufer und Übergabe
- Es steht dabei, in wie vielen von zehn Fällen das Gebiet stimmt, und ob etwas schon hinaus auf See getrieben sein kann
- Kein Ergebnis bei Sturmflut, oberhalb eines geschlossenen Sperrwerks oder wenn Tidezeiten fehlen
- Wind Stunde für Stunde. Drückt er ans Ufer, gilt das Gebiet für beides: dort hängen geblieben oder weitergetrieben
- Das Suchgebiet aktualisiert sich alle fünf Minuten, bei neuen Angaben sofort. Ändern zwei Geräte gleichzeitig, geht nichts still verloren
- Flugplan: wie weit die Drohne von eurem Startplatz aus kommt, wie viele Akkuladungen es braucht und von welcher Brücke aus es weitergeht, gerechnet wie in der Flugzeit-Kalkulation
- Drift vor Ort messen, mit der Drohne über einem treibenden Gegenstand, am Kanal auch vom Ufer aus
- Text für die Leitstelle, mit der Lage des Gebiets in Grad und Minuten
- Suchgebiet auf Klick in eine UAV-BOS-Mission zeichnen: mit Uhrzeit im Namen, alle fünf Minuten erneuert, mit dem Ende der Suche entfernt. Steht dort noch etwas Altes, sagt das Programm es
- Vorführung mit erfundenem Wind, erfundener Tide und erfundener Drohne

Noch nicht geprüft: die Rechnung an einer echten Drift, die Ems an einer zweiten Strömungsmessung, das Messen mit einer echten Drohne, das Zeichnen im echten UAV-BOS, der Betrieb auf einem echten Raspberry Pi und Windows-PC. Wie viel am Ufer hängen bleibt, ist angenommen. Die übrige Nordseeküste fehlt, dort nennt das Programm Leitstelle und Seenotleitung.
