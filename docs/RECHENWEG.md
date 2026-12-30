# So rechnet das Programm

Zahlen und Quellen stehen in den [Grundlagen](GRUNDLAGEN.md).

## Was das Programm leistet und was nicht

**Es ist eine Suchhilfe für die ersten zwei Stunden, kein Drift-Simulator.** Das ist das wichtigste Ergebnis der Recherche:

| Gewässer | Was hilft | Was das Programm liefert |
|---|---|---|
| **Kanäle, Häfen** | Abschnitt zwischen zwei Schleusen komplett abfliegen. Ein Bild aus 50 m Höhe ist breiter als der Kanal | Abschnitt, Reihenfolge, Flugzeit, zuerst abzusuchendes Ufer |
| **Tideems** Papenburg bis Emden | Die Rechnung hilft hier am meisten: schmal, gut 3 km Drift pro Stunde, und kein amtliches Werkzeug gefunden | Flussstrecke mit Uhrzeit, Kenterpunkt |
| **Dollard, Emsmündung** | Mit Vorhersage steigt die Chance in der ersten Stunde etwa auf das Dreifache. Nach zwei Stunden ist das Gebiet zu groß für eine Drohne | Gebiet mit Uhrzeit, danach Uferabschnitte und Übergabe |
| **Nordseeküste** | Zuständig ist MRCC Bremen | Noch keine Rechnung, nur Leitstelle und Seenotleitung |

**So groß ist die Chance höchstens, dass eine Akkuladung der M30T die Stelle überfliegt** (0,41 km², gerechnet, ohne übersehene Personen):

| Zeit seit der letzten Sichtung | rund um die letzte Position | mit Vorhersage | mit Vorhersage und Driftmessung vor Ort |
|---|---|---|---|
| Innere Ems, Dollardmündung: 30 min | 9 % | 27 % | **44 %** |
| 1 Stunde | 3 % | 9 % | **20 %** |
| 2 Stunden | 1 % | 2 % | 4 % |
| Emsmündung: 30 min | 14 % | 38 % | **52 %** |
| 1 Stunde | 4 % | 16 % | **28 %** |
| 2 Stunden | 1 % | 5 % | 8 % |

Daraus folgt:
1. **Schnell sein zählt mehr als genau rechnen.** Die Eingabe muss in unter einer Minute fertig sein.
2. **Die Driftmessung mit der Drohne ist das stärkste Werkzeug** und braucht kaum Technik.
3. **Ab zwei bis drei Stunden auf offenem Tidewasser gibt es kein Fluggebiet für eine Drohne mehr** (mehr als 8 km²), sondern Uferabschnitte und den Text zur Übergabe.

## Regeln, die immer gelten

- **Erste Zeile auf allen Tidegewässern:** „Leitstelle und MRCC Bremen informiert?“ Deren Suchgebiet gilt immer vor unserem.
- **Nie ein einzelner Pfeil oder Punkt.** Immer eine Fläche oder Strecke mit Gültigkeit, zum Beispiel „14:00 bis 14:20“. Die Tide dreht, ein Pfeil führt in die Irre.
- **Die Unsicherheit steht als Zahl dabei.** Unbekanntes macht das Gebiet größer, nie kleiner.
- **Im laufenden Einsatz alle fünf Minuten neu**. Dazwischen bleibt das Gebiet stehen, damit eine Drohne es abfliegen kann. Geänderte Angaben und eine neue Driftmessung zählen sofort. Das gilt auch für die Fläche in UAV-BOS.
- **„Gilt hier nicht“ statt einer falschen Zahl:** Sturmflut, geschlossenes Ems- oder Ledasperrwerk, fehlende Daten.
- **Kein Zeichnen ohne Klick.** Die API von UAV-BOS kann Elemente nur anlegen und löschen. Fällt das Netz aus, bleibt ein altes Gebiet stehen und ist bei 1,2 m/s nach zehn Minuten 0,7 km falsch. Darum steht die Uhrzeit im Namen jeder Fläche.
- **Keine Überlebenszeit als Grund aufzuhören** und kein Enddatum für das Auftauchen. Das entscheidet die Einsatzleitung.
- **Uhrzeit und Datum groß anzeigen.** Eine Stunde Irrtum sind bei 1,2 m/s 4,3 km.

## Rechenweg je Gewässer

### Kanäle und Häfen
Kein Strömungsmodell. Der Abschnitt zwischen zwei geschlossenen Bauwerken (Schleuse, Wehr, Siel, Schöpfwerk) wird ganz abgeflogen, Start an der letzten Position.
- **Langsamster und schnellster Fall** legen fest, was zuerst kommt: von „treibt nicht“ bis „voller Wind längs plus stärkste Strömung“.
- **Beide Ufer**, außer der Wind steht mehr als etwa 45° quer. Dann zuerst das Ufer in Lee: Bei 5 m/s Querwind ist eine Person rechnerisch nach etwa 4 Minuten aus der Kanalmitte am Ufer, mit großer Streuung bis etwa 15 Minuten.
- **Fallen zuerst:** Spundwand in Lee, Kurven, Schilf, Brücken, festgemachte Boote, Schleusentore. In einem kalifornischen Fluss blieben Puppen in rund 90 % von 206 Versuchen binnen Stunden hängen.
- **Ems-Jade-Kanal:** „Flussab nach Emden“ ist kein guter Standard. Die mittlere Strömung ist nur 0,04 m/s, sie lief in 16 % der Zeit rückwärts, und Südwestwind schiebt genau dagegen.
- **Warnzonen für die Einsatzkräfte:** Siele und Schöpfwerke Knock, Greetsiel, Leybuchtsiel, Sautel, Petkum, Borßum, Große Seeschleuse.
- **Tideabhängig und darum im Ems-Modell:** Leda, Jümme und der Nordgeorgsfehnkanal unterhalb der Schleuse I.

### Tideems (Papenburg bis Emden)
Der Punkt wandert auf der Flussachse.
- **Kentern** aus der Wasserstandsvorhersage des BSH.
- **Geschwindigkeit je Flusskilometer** aus der Literatur, mit gemessener Form über die Tide: langsamer Anstieg zu gleichmäßiger Ebbe, frühe Flutspitze, die abklingt. **Keine Sinuskurve**, die liegt nach drei Stunden in jedem zehnten Fall über 7 km daneben.
- **Oberfläche ist schneller als das Tiefenmittel:** Ebbe Faktor 1,4 bis 1,5, Flut etwa 1,0. Beruht auf einer einzigen Messung (Jemgum, 19 Stunden) und muss an einer zweiten bestätigt werden.
- Schalter **„Emssperrwerk zu“**, auch bei Schiffsüberführungen der Meyer Werft. Dann gilt die Tabelle oberhalb von Gandersum nicht.

### Dollard und Emsmündung
1.000 bis 3.000 Teilchen, jedes mit eigenem, dauerhaftem Fehler für Strömung, Wind, Zeit und Abdrift.
- **Zwei Quellen nebeneinander:** Strömungsvorhersage des BSH und Gezeitenstromatlas des BSH. Keine ist überall besser, gezeigt wird die Fläche, die beide abdeckt. Liegen sie weit auseinander, ist das eine Warnung.
- **Stranden** auf trockenfallenden Flächen und wieder aufschwimmen.
- Startwerte für den 90-%-Radius nach 1 und 3 Stunden: Emsmündung 1,4 und 3,3 km, innere Ems und Dollardmündung 2,2 und 5,1 km.
- Für die Watten im südlichen Dollard gibt es keine einzige Messung. Das steht so auf der Seite.

### Nordseeküste
**Noch nicht gebaut.** Geplant: wie Emsmündung, dazu der windgetriebene Strom nördlich der Inseln (etwa 2,7 % des Windes, 20 bis 25° nach rechts). Bei Sturmflut gesperrt.

### Reichweite und Startplätze (gilt überall)
Ein Suchgebiet lockt weit hinaus. Darum gilt:
- **Kein Gebiet ohne Flugplan:** Zu jedem Abschnitt steht dabei, wie weit die Drohne von diesem Startplatz aus kommt, gerechnet mit dem Kern der Flugzeit-Kalkulation: Wind in Flughöhe, vorsichtiger Heimweg, mindestens 25 % bei der Landung.
- **Eine feste Grenze für die Entfernung vom Piloten gibt es nicht**, nur der Akku zählt. Sie lässt sich in den Einstellungen setzen. Ob der Funk so weit reicht, rechnet das Programm nicht.
- **Reicht es nicht, schlägt das Programm den nächsten Startplatz vor:** Brücken und Straßen am Kanal, so gewählt, dass die Abschnitte aneinander anschließen.
- **Was von keinem Startplatz aus geht, wird als Lücke gezeigt**, nicht verschwiegen.
- Während des Flugs gilt die Umkehranzeige der Flugzeit-Kalkulation.

## Daten

| Zweck | Mit Internet | Ohne Internet |
|---|---|---|
| Strömung See, Emsmündung, Dollard | BSH, Gebiet „ofi“: 0,9 km, alle 15 min, 3 Tage voraus, zweimal täglich, rund 6 MB | letzte Vorhersage, Gezeitenstromatlas (0,3 MB) |
| Wasserstand, Kentern | BSH-Vorhersage, 6 Tage voraus | gespeicherte Vorhersage |
| Wind | Open-Meteo | letzter Wert, eigene Eingabe |
| Kanalnetz | – | OpenStreetMap, Bauwerke und Breiten von Hand geprüft |
| Drohnenposition | UAV-BOS | Eingabe von Hand |

Alle Quellen sind frei und ohne Anmeldung. **Nicht benutzt:** Meeresströmung von Open-Meteo (im Dollard und bei Borkum unbrauchbar) und das BSH-Gitter östlich von Emden. Messwerte von PEGELONLINE und die Strömungsmessung Eemshaven dienten nur zum Prüfen der Rechnung, das Programm selbst fragt sie nicht ab.
