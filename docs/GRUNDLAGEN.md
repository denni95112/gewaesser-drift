# Grundlagen

Recherche vom 25.12.2026. Vier Themen, jedes von einer zweiten Stelle gegengeprüft: Von den geprüften Aussagen hielten 76, 55 mussten berichtigt werden, 3 waren falsch, 2 ließen sich nicht prüfen. Hier steht der berichtigte Stand.

**Kennzeichen:** (G) gemessen, (R) eigene Rechnung, (L) Literatur, (A) Annahme.

## 1. Strömung

### Quellen
| Quelle | Inhalt | Lizenz | Brauchbar für |
|---|---|---|---|
| [BSH-Vorhersage](ftp://ftp.bsh.de/Stroemungsvorhersagen/README_en_de.txt), Gebiet „ofi“ | 6 bis 7,75° O, 53 bis 54,25° N, 0,5 Seemeilen, 15 min, 3 Tage, zweimal täglich | CC BY 4.0 | Küste, Emsmündung, Dollard bis Emden |
| [BSH-Gezeitenstromatlas](https://gdi.bsh.de/en/data/Tidal-currents-German-coastal-waters-and-neighbouring-regions.zip) | stündlich von 6 h vor bis 6 h nach Hochwasser Helgoland, 900 m, Mittel/Spring/Nipp | dl-de/by-2-0 | dieselben Gewässer, ohne Internet |
| [BSH-Wasserstandsvorhersage](https://gdi.bsh.de/ldproxy/rest/services/WaterLevelForecast/collections/waterlevelforecastdata/items?f=json&bbox=6.4,52.9,8.2,54.2) | 22 Orte, 6 Tage voraus, auch Papenburg, Leerort, Emden | CC BY 4.0 | Kentern, Sturmflut erkennen |
| [PEGELONLINE](https://www.pegelonline.wsv.de/webservice/dokuRestapi) | Wasserstand jede Minute, Wind in Emden, Knock, Terborg. **Keine Strömung** | DL-DE Zero 2.0 | Kentern auf der Ems |
| [Rijkswaterstaat](https://ddapi20-waterwebservices.rijkswaterstaat.nl/ONLINEWAARNEMINGENSERVICES/OphalenWaarnemingen), Eemshaven | gemessene Strömung alle 10 min. Der Betrag trägt ein Vorzeichen, die Richtung stimmt schon | CC0 laut Website | Kontrolle |

- Die BSH-Werte sind Mittel der oberen 5 m, nicht die Haut des Wassers. (L)
- Die GRIB1-Dateien sind einfach gepackt (16 Bit, bzip2) und ohne fremde Bibliothek lesbar. (G)
- **Open-Meteo Marine ist hier unbrauchbar:** Bei Borkum kehrt der Strom nie um, in Leer gibt es keinen Wert. (G)
- Das BSH-Gitter ist bei Pogum viel zu langsam (0,5 bis 0,8 statt rund 1,4 m/s) und darf östlich von Emden nicht benutzt werden. (G/L)

### Wie gut sind sie?
Mittlerer Vektorfehler gegen Messungen:

| Ort | Strömung selbst | Atlas | Vorhersage |
|---|---|---|---|
| Eemshaven (Nov./Dez. 2026, 24 Fenster) | 0,73 m/s | **0,21 m/s** | 0,30 m/s |
| Fahrwasser Emden (Aug. 2018) | bis 1,7 m/s | 0,39 m/s | **0,29 m/s** |
| Gatjebogen, Knock, Geise, Dollardmündung | 1,1 bis 1,4 m/s Spitze | 0,32 bis 0,36 | 0,28 bis 0,36 |

Beide Quellen sind also etwa gleich gut, und jede versagt woanders. Der Atlas ist in der inneren Ems 15 bis 45 % zu langsam.

**Fehler der Position nur durch die Strömung** (Median / 90 %), Atlas mit gemessenem Hochwasser:

| Ort | 1 h | 3 h | 6 h |
|---|---|---|---|
| Eemshaven | 0,6 / 1,1 km | 1,6 / 2,8 km | 2,3 / 3,9 km |
| Gatjebogen bis Emden | 1,0 / 1,8 km | 2,4 / 4,7 km | – / 6,6 km |
| ganz ohne Strömung gerechnet, Eemshaven | 2,4 / 3,8 km | 6,8 / 10,1 km | 9,8 / 14,6 km |

- Mit Abdrift (5 m/s Wind), 100 m Ortsfehler und 10 min Zeitfehler: 90-%-Radius **1,4 / 3,3 / 5,4 km** bei Eemshaven und **2,2 / 5,1 km** in der inneren Ems nach 1 / 3 / 6 h. (R)
- Eine Uhr, die 30 min nachgeht, kostet rund 1 km nach 3 h. (R)
- **Sturmflut:** Am 19.02.2022 lagen Atlas und Modell am einzigen Messpunkt nach 6 h beide rund 8 km daneben. (R)
- Nördlich der Inseln fehlt im Atlas der Windstrom: etwa 2,7 % des Seewindes, 20 bis 25° nach rechts. Im Watt etwa 0,7 %, in Ems und Dollard nichts. (R)

### So im Programm geprüft (25.12.2026)
Atlas um 15 Minuten vorgestellt und zwischen 6,9 und 7,13° O bis zum 1,5-Fachen verstärkt. Fehler der Position (Median / 90 %):

| Messpunkt | 1 h | 3 h |
|---|---|---|
| Eemshaven | 0,5 / 0,9 km | 1,2 / 2,1 km |
| Gatjebogen | 0,8 / 1,5 | 1,8 / 3,5 |
| Knock | 0,9 / 1,4 | 2,3 / 3,3 |
| Geise | 1,1 / 1,7 | 2,9 / 4,2 |
| Dollardmündung | 1,0 / 1,7 | 2,6 / 4,1 |
| Emder Fahrwasser | 0,9 / 1,5 | 2,5 / 3,8 |

Ein gedachter Treibkörper, der zwischen den fünf Punkten von August 2018 mit der gemessenen Strömung wandert, lag nach 1, 2 und 3 Stunden in **99 %** der Fälle im ganzen Gebiet (gedacht sind 90 %) und in **57 bis 61 %** im „zuerst“-Gebiet (gedacht sind 50 %), bei Eemshaven nach 1 Stunde in 98 und 67 %. Verstärkung und Prüfung beruhen auf denselben Messungen, eine unabhängige fehlt.

- **Der Fehler ist quer zur Strömung fast so groß wie längs:** 0,11 bis 0,21 gegen 0,12 bis 0,28 m/s im Mittel einer Stunde. (R)
- **Was „in 9 von 10 Fällen“ zählt:** alle Fälle, auch die am Ufer, in der Ems und die schon hinaus getriebenen. Liegen nur 6 von 10 im markierten Gebiet, steht das so da. Zuerst kommt, was je Flugminute am meisten bringt, egal ob Wasser, Fluss oder Ufer. An 240 zufälligen Stellen nachgezählt: nie zu viel versprochen.
- **Ufer:** Wasser läuft am Ufer entlang und nicht hindurch. Stranden kann nur, was der Wind dagegendrückt: nach 30 m Druck (in 6 von 10 Fällen) oder 120 m, auch an der Ems. Gemessen hat es niemand (A). Darum rechnet das Programm **beide Fälle getrennt**, bleibt hängen und treibt weiter, und das Gebiet muss für jeden davon stimmen. An 360 zufälligen Stellen lagen im Mittel 95 bis 98 % jeder Hälfte darin, auch wenn der Wind unbekannt und in Wahrheit null war. (R)
- **Hafenbecken** (Ufer in mindestens 11 von 16 Richtungen innerhalb von 700 m): Das BSH-Gitter kennt sie nicht. Gerechnet ist mit irgendetwas zwischen Stillstand und voller Strömung von draußen, meist wenig. (A)
- **Jenseits von 53,6° N und 6,5° O** wird weitergerechnet, bis 53,85° N und 6,35° O: Mit der nächsten Tide kommt vieles zurück, und Juist, Memmert und Norderney liegen gleich dahinter. Beginnen kann eine Suche dort nicht, geprüft ist nichts.
- **Driftmessung:** verliert in zwei Stunden und über vier Kilometer zwei Drittel ihres Gewichts. Zwischen den Messpunkten von 2018 sagte der Fehler des einen auf 3 bis 11 km kaum etwas über den nächsten. (R)
- **Geise-Leitdamm** (Lage aus OpenStreetMap): trennt das Emder Fahrwasser vom Dollard. Östlich von 7,178° O gilt im Fahrwasser das Flussmodell, südlich des Damms bis zum Rheiderland das BSH-Gitter.
- **Lücken:** Fehlt eine Datei der Vorhersage, gilt für diese Zeit nur der Atlas. Die beiden neuesten Rechnungen des BSH bleiben gespeichert.

### Tideems
| Ort | Flut / Ebbe, Spitze im Fahrwasser, Tiefenmittel | Hochwasser nach Helgoland | Niedrigwasser nach Helgoland |
|---|---|---|---|
| Emden | 1,2–1,5 / 1,35–1,5 m/s | +41 min | −13 min |
| Pogum | 1,4 / 1,4 | +53 | +8 |
| Terborg | 1,4 / 1,0 | +56 | +47 |
| Leerort | 1,5 / 1,0 | +58 | +87 |
| Papenburg | 0,55 / 0,9 | +43 | +146 |

Geschwindigkeiten: Modell, Zustand 2005, [Herrling u. a. 2014](https://www.nlwkn.niedersachsen.de/download/150410/). Zeiten: Median 24.11. bis 25.12.2026 aus PEGELONLINE. Borkum: Hochwasser −42 min, Niedrigwasser −73 min.

- **Vor Emden widersprechen sich die Quellen:** Das Modell nennt 1,4 m/s Ebbe im Tiefenmittel. Im Emder Fahrwasser, 3 km westlich des Hafens, wurden im August 2018 in den oberen 5 m im Mittel 0,9 bis 1,0 m/s gemessen, die Flut passt (1,07 zu 1,2 m/s). Das Programm nimmt an der Oberfläche rund 1,3 m/s und dort einen größeren Fehler (0,37 statt 0,25 m/s). (R)
- Je weiter oben, desto kürzer und stärker die Flut: bei Rhede etwa 3 h Flut und 9 h Ebbe. Der Strom kentert nahe am örtlichen Hoch- und Niedrigwasser. ([Maushake 2020](https://www.dhyg.de/images/fachbeitraege/DOI_10.23784_HN115_08.pdf))
- **Die Oberfläche ist schneller:** [Jemgum, 19 h im November 2014](https://doi.org/10.1594/PANGAEA.890581): oberster Meter bis 1,50 m/s Ebbe und 1,34 m/s Flut, Tiefenmittel 1,08 und 1,02 m/s. Drift an der Oberfläche in einer Ebbe 29 km. (G)

| Rechenweg, geprüft an Jemgum | 1 h (Median / 90 %) | 3 h |
|---|---|---|
| Sinuskurve mit den Spitzen der Tabelle | 1,1 / 2,6 km | 2,6 / 7,0 km |
| gleichbleibende Mittelwerte, Ebbe × 1,4 | 1,0 / 1,5 km | 1,8 / 4,4 km |
| gemessene Form | 0,2 / 0,8 km | 0,8 / 1,5 km |

| **so im Programm**, Tide aus den Pegelzeiten | 0,1 / 0,4 km | 0,2 / 0,9 km |

Die letzten beiden Zeilen sind an derselben Messung angepasst und brauchen eine unabhängige Prüfung. Das Programm rechnet darum mit einem viel größeren Fehler: 1,5 km nach einer und 4,5 km nach drei Stunden (90 %).

- **Emssperrwerk:** schließt bei Sturmflut und für Schiffsüberführungen. Dann gilt oberhalb von Gandersum nichts davon. Eine flexible Tidesteuerung ist im Genehmigungsverfahren, danach muss die Tabelle neu.
- **Ledasperrwerk:** schließt rund 120-mal im Jahr.

## 2. Kanäle

- **Ems-Jade-Kanal, Wolthuser Brücke** (NLWKN, Oktober 2021 bis Februar 2023, alle 5 min): im Mittel 1,84 m³/s nach Emden, das sind rund 0,04 m/s. In 15,7 % der Zeit rückwärts, dabei höchstens 9,1 m³/s, rund 0,2 m/s. Die stärkste Strömung Richtung Emden ist nicht veröffentlicht. ([Fachbeitrag WRRL](https://www.nlwkn.niedersachsen.de/download/217241/Unterlage_C_Fachbeitrag_WRRL.pdf.pdf))
- 23 bis 24 m breit, bei Riepe fast durchgehend Spundwand auf beiden Seiten. Wer hineinfällt, kommt dort kaum allein heraus.
- Kesselschleuse bis Schleuse Rahe: 19,4 km, Achse im Mittel 058°. Südwestwind weht längs und gegen die mittlere Strömung. Wasserscheide ist die Schleuse Wiesens.
- **Anstau durch Wind** (R): 3 cm bei 5 m/s, 17 cm bei 10 m/s, 47 cm bei 15 m/s, rund 1 m bei 20 m/s.
- **Läuft ein Siel oder Schöpfwerk** (R): Ems-Jade-Kanal 0,2 bis 0,3 m/s, Knockster Tief 0,2 bis 0,55 m/s, dort auch ohne Pumpen, wenn das Siel bei Niedrigwasser offen ist.
- **Pumpen:** Knock 60 m³/s, Leybuchtsiel 45, Moormerland 40, Sautel 32, Borßum 24, Greetsiel 13,5. Ältere Quellen nennen andere Werte. ([KLEVER-Risk](https://www.uol.de/fileadmin/user_upload/proj/klever/KLEVER-Risk/KLEVER-Risk-Ergebnisbroschuere.pdf))
- **Durchlässe** in Knock rechnerisch bis 3,3 m/s, im Mittel eher 0,5 bis 0,9 m/s.
- Rund 60 GPS-Treibkörper in niederländischen Kanälen bewegten sich in kurzen Schüben mit langen Pausen, blieben am Ufer und hingen an Pflanzen, Booten und Bauwerken. ([EGU26-3290](https://meetingorganizer.copernicus.org/EGU26/EGU26-3290.html))
- Wind hinter Bäumen ist bis zum etwa 50-Fachen ihrer Höhe geschwächt. Ein Kanal hinter einer Baumreihe liegt ganz im Schutz.
- **OpenStreetMap** taugt als Netz ohne Internet, aber nicht für Breiten (Ems-Jade-Kanal mit 8 m eingetragen) und nicht für die Fließrichtung. Breiten aus Wasserflächen oder amtlichen Daten des LGLN (CC BY 4.0).
- **Flugzeit bei 8 m/s ohne Wenden** (R): Kesselschleuse bis Rahe 40 min, Rahe bis Wiesens 20 min, letzte 6 km Knockster Tief in zwei Bahnen 25 min.

**Lücke:** Zu Großefehn- und Rhauderfehnkanal wurde fast nichts gefunden. Ohne laufendes Siel ist „nur Wind“ dort eine Annahme.

## 3. Abdrift durch Wind

Anteil am Wind in 10 m Höhe, gemessen auf offener See:

| Typ | mit dem Wind | quer | Streuung | Quelle |
|---|---|---|---|---|
| Person, Zustand unbekannt | 0,96 % | 0,54 % | 12,0 cm/s | Allen 2005 |
| Person senkrecht mit Weste | 0,48 % | – | 8,3 cm/s | Allen 2005 |
| Person sitzend mit Weste | 1,60 % − 4,0 cm/s | – | 2,4 cm/s | Allen 2005 |
| regungslos, mit dem Gesicht nach unten | 2,26 % (Gerade durch null) | – | – | MET Norwegen 17/2010, Tabelle 9 |
| Stand-up-Paddler | 4 bis 16 % je nach Haltung | – | groß | [Sherwood 2023](http://web.archive.org/web/20250811180505id_/https://britishcanoeingawarding.org.uk/offshore-winds-and-their-effects-on-stand-up-paddleboards/) |
| offenes Schlauchboot | 5,3 % + 9,9 cm/s | 2,3 % | 9,8 cm/s | Allen & Plourde 1999 |

- Jedes Teilchen bekommt einen eigenen, dauerhaften Fehler. Rauschen in jedem Schritt macht die Fläche viel zu klein. ([Breivik & Allen 2008](https://arxiv.org/pdf/1111.1102))
- **Für Kanäle gelten die Werte nur als schnellster Fall**, null als langsamster. Die Zeile „regungslos“ mit festem Zuschlag (10,2 cm/s) darf dort nicht benutzt werden: Sie lässt einen Körper ohne Wind 370 m in der Stunde treiben.
- IAMSAR Band III sagt, Personen hätten keine Abdrift. Das Programm erklärt den Unterschied in einem Satz.
- **Beispiele aus der Praxis:** Im Tyrrhenischen Meer lag eine Person 2013 außerhalb der gerechneten Wolke, 9 km neben der besten Gruppe. In der inneren Deutschen Bucht lag der Fehler nach 25 h im Median bei 4,6 km.

## 4. Untergegangene Personen

Sachlich gehalten, weil es die Suche bestimmt:
- Süßwasser: 36 von 50 sanken, 14 blieben oben. Unter etwa 7 °C blieb zunächst keiner oben, über 65-Jährige deutlich öfter. ([Delhez u. a. 2026, Vorabdruck](https://egusphere.copernicus.org/preprints/2026/egusphere-2026-5071/egusphere-2026-5071.pdf))
- Salzwasser: Rechnerisch würden rund 69 % der Körper schwimmen, im Süßwasser 7 %.
- In stillem Wasser liegt der Körper meist in etwa Wassertiefe neben der Stelle des Untergehens. Ab etwa 0,6 m/s am Grund kann er sich bewegen.
- Wieder auftauchen im Mittel nach etwa 97 Gradtagen (rund 10 Tage bei 10 °C), einzelne viel später. **Darum nennt das Programm kein Enddatum.**

## 5. Was die Drohne sieht

- Bildbreite der Wärmebildkamera senkrecht aus 50 m: M30T 42 m, M4T 32 m, H20T 28 m. (R)
- Bester passender Versuch (Nacht, Wasser 20,7 °C, bekannte Stelle): Schwimmer bis 110 m Höhe sichtbar, dort nur noch 3 Bildpunkte. ([Quelle](https://www.mdpi.com/2504-446X/8/3/76))
- **Wie wahrscheinlich eine kleine Drohne eine Person findet, hat niemand veröffentlicht.** Startwert (A): 40 bis 60 m Höhe, Kamera fast senkrecht, Bahnen enger als die Bildbreite.
- Bei 1 m/s Strömung wandert das Wasser während einer 500-m-Bahn um 62 m, mehr als eine Bildbreite. Das Suchmuster muss mitwandern.

## 6. Wer führt, was erlaubt ist

- **See und Seeschifffahrtsstraßen:** MRCC Bremen (DGzRS). Dazu zählen auf dem Papier die Ems bis Papenburg und die Leda bis zur Seeschleuse Leer. **Binnen:** Leitstelle. Eine veröffentlichte Absprache dazwischen gibt es nicht, darum fragt das Programm immer nach beiden.
- **Dollard:** Die [veröffentlichte Linie](https://denizcilik.uab.gov.tr/uploads/pages/aakkm-mevzuat/global-sar-plan.pdf) (IMO SAR.8/Circ.4, 2012) beginnt an der Dollardmündung und klärt den Dollard selbst nicht. Die Niederlande könnten zuständig sein (Den Helder). Muss erfragt werden.
- MRCC rechnet mit dem Programm SARIS und Daten des BSH: Kreis mit etwa 30 % der Gesamtdrift um den Endpunkt. **Als einzige Regel taugt das hier nicht:** In der inneren Ems lag die wahre Position nur in 25 bis 28 % der Fälle darin. (R)
- BSH rechnet Drift für Behörden rund um die Uhr, nennt die Tideems aber nicht.
- Treibende Gegenstände auf der Ems, die den Verkehr behindern, sind der **Verkehrszentrale an der Knock** zu melden (Art. 27 Schifffahrtsordnung Emsmündung). Das gilt auch für eigene Treibkörper.
- BOS sind nach § 21k LuftVO von den Geozonen befreit, nicht von Kontrollzonen wie Wittmund. Der Nationalpark nimmt Gefahrenabwehr aus, Übungen nicht sicher.
- Für Flüge über niederländischem Gebiet wurde keine Regel gefunden.

Das ist keine Rechtsberatung.
