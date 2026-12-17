# Das Handbuch des Karteneditors

Dieses Handbuch erklärt den Karteneditor des Remakes von *Die Siedler: Aufbruch der Kulturen*: jedes Menü, jeden Modus, jedes Werkzeug und jede Option, und wie man damit eine Karte macht, die sich gut spielt.
Lies es neben dem Editor; die Bilder zeigen den Editor, wie er im Spiel aussieht.

[TOC]

## Erste Schritte

### Was der Editor tut

Der Karteneditor macht und ändert Karten für das freie Spiel, für Mehrspielerpartien und für Kampagnen. Er zeigt die Karte so, wie das Spiel sie zeichnet, und jede Änderung läuft durch dieselben Regeln wie im Spiel:
ein Gebäude, ein Baum oder ein Bodenschatz kann nur dort stehen, wo das Spiel es erlauben würde. Eine Karte, die der Editor annimmt, ist also eine Karte, die das Spiel spielen kann.
Beim Bearbeiten steht die Zeit still: nichts wächst, niemand läuft. Jede Änderung lässt sich rückgängig machen.

Den Editor erreichst du im Hauptmenü über **Extras**, dann **KARTENEDITOR**. **Datei, Editor verlassen** bringt dich zurück.

### Der Bildschirm

![Der Editor: oben die Menüs und die Symbolleiste, links die Objektliste, in der Ecke die Minikarte, unten die Statusleiste](pictures/de/screen.jpg)

| Teil | Was es ist |
|---|---|
| Menüleiste | Datei, Erzeugen, Bearbeiten, Ansicht, Werkzeuge, Gehe zu und Hilfe (unten beschrieben) |
| Symbolleiste | Runde Knöpfe für die Dateiaktionen, die Bearbeitungsmodi und drei Dialoge. Das Symbol des aktiven Modus ist grün umrandet. Der Hinweistext eines Symbols nennt Namen und Taste. |
| Objektliste und Pinselliste | Die beiden Reiter links: **Objekte** listet alles, was du setzen kannst, **Pinsel** die Pinsel. Zieh den rechten Rand des Feldes, um es breiter zu machen. |
| Werkzeugfeld | Unten rechts: die Optionen des aktiven Modus (Radius, Stärke, der Spieler, dem ein Gebäude gehört, ...) und die Maustasten, die er benutzt. |
| Minikarte | Die Ecke oben rechts: die ganze Karte von oben. Ein Klick oder Ziehen darauf verschiebt die Ansicht. |
| Statusleiste | Die unterste Zeile: was unter dem Mauszeiger liegt, das aktive Werkzeug, die Karte und Meldungen. Ein Rechtsklick wählt die angezeigten Felder; ein Feld auf ein anderes ziehen ändert die Reihenfolge. |
| Kartenansicht | Der Rest: die Karte mit den Überlagerungen des Editors. |

### Sich bewegen

Die Kamera bewegt, dreht, neigt und zoomt frei:

* Mit der **mittleren Maustaste** ziehen verschiebt die Ansicht über die Karte.
* **Umschalt** und die mittlere Taste gedrückt halten und ziehen dreht und neigt die Ansicht.
* Das **Mausrad** zoomt. **Strg** + Mausrad zoomt nicht: es ändert den Radius des aktiven Werkzeugs.
* Auch die Kameratasten des Spiels (Pfeiltasten, W A S D und die anderen in den Einstellungen des Spiels belegten) funktionieren, soweit ein Modus die Taste nicht für sich selbst braucht.
* **Gehe zu** (Menü) springt zur Kartenmitte, zur Startposition eines Spielers oder zu einem benannten Punkt.

Die vollständige Liste der Tasten steht unter **Hilfe, Tasten und Maustasten** und am Ende dieses Handbuchs.

### Zwei Aussehen

Standardmäßig trägt der Editor das Aussehen des Spiels: Messingrahmen, runde Knöpfe, die Schriften des Spiels. **Ansicht, Aussehen, Schlicht** schaltet auf die schlichten Bedienelemente von Godot um, die kleiner und
nüchterner sind; **Wie im Spiel** bringt das erste zurück. Die Wahl bleibt erhalten.

![Das schlichte Aussehen](pictures/de/look-plain.jpg)

### Die Objektliste

Der Reiter **Objekte** links enthält alles, was du setzen kannst, in Abschnitten:

| Abschnitt | Enthält |
|---|---|
| Vorkommen | Bäume, Steine und anderes, was Siedler abernten |
| Bodenschätze | die Bodenschätze (Erz, Kohle, Gold, Salz, Edelsteine, Wasser, Fisch), jeder mit einem Farbfeld der Farbe, die die Überlagerung Bodenschätze benutzt |
| Texturen | die Bodentexturen, hinter jedem Namen die Symbole dessen, was sie erlauben: ein Haus für Gebäude, eine Spitzhacke für Minen, ein Anker für Schiffsgrund |
| Dekoration | Dekoration, die nicht blockiert |
| Blockierende Dekoration | Dekoration, die ihr Feld blockiert |
| Höhlen | Tierhöhlen: wo Tiere entstehen |
| Tiere | einzelne Tiere |
| Umgebungsgeräusche | Geräusche, die dort spielen, wo du sie hinsetzt. Ein Klick auf eines spielt es ab. |
| Gebäude, Schiffe, Truhen | Gebäude des Volkes des gewählten Spielers, Schiffe und Truhen mit Waren (nur das Remake-Format hält sie) |
| Spawnpunkte, Benannte Punkte | Orte, die ein Kartenskript beim Namen benutzt |

Jeder Eintrag hat links ein Bild des Objekts: eine Textur als Stück Boden, die anderen einmal vom Renderer des Spiels gezeichnet.
Mit dem Mauszeiger auf einem Eintrag siehst du das Bild groß, mit dem vollen Namen. Das Auswahlfeld **Biom** schränkt die Liste auf das ein, was zu einer Landschaft gehört
(Wiese, Hochland, Wüste, Schnee, Lava); **Alle Biome** zeigt alles. Das Suchfeld über der Liste findet einen Eintrag nach dem Namen in jedem Abschnitt. Ein Abschnitt öffnet und schließt sich mit einem Klick auf seinen Pfeil.

Klicke einen Eintrag an, um ihn zu wählen; die Modi Hinzufügen, Füllen und Pinsel setzen ihn dann. Das Feld ist so breit, wie du es machst: zieh seinen rechten Rand. Die Breite bleibt erhalten.
Manche Einträge sind als veraltet markiert und werden nicht angeboten: das Wasserschild des Geologen zum Beispiel markiert in einer Partie nichts.
Eine Karte, die schon eines hat, behält es, und die Werkzeuge greifen und entfernen es weiterhin.

## Eine erste Karte, Schritt für Schritt

Dieses Kapitel geht durch das Machen einer Karte. Jeder Schritt nennt das Menü, den Modus oder den Dialog, der es tut; die Einzelheiten folgen in den späteren Kapiteln.

### 1. Eine neue Karte machen

**Datei, Neu** (das Symbol mit dem weißen Blatt) fragt nach einem Namen, nach Breite und Höhe in Feldern, der Bodentextur und der Höhe des Bodens. Wähle eine Größe, die zu den Spielern passt:
115 x 115 Felder sind eine kleine Karte für zwei Spieler, die großen Karten haben 512 oder mehr.

![Der Dialog Neue Karte](pictures/de/new-map.jpg)

Statt einer flachen Karte kannst du eine **erzeugen**: **Erzeugen, Karte erzeugen** macht Hügel aus Rauschen oder aus zwei Bildern (siehe Erzeugen unten),
und **Erzeugen, Höhenkarte anwenden** nimmt die Höhen aus einem grauen Bild.
Um mit einer vorhandenen Karte anzufangen, benutze **Datei, Öffnen**: die Karten des Spiels und deine eigenen stehen in der Liste.

### 2. Das Land formen

Wähle **Höhen** (Taste H) und hebe den Boden mit der linken Taste an, senke ihn mit der rechten; halte die Leertaste zum Glätten.
Wasser ist überall dort, wo der Boden unter dem Wasserspiegel liegt: senke den Boden für ein Meer und hebe ihn für eine Insel.
Halte Strg und drehe das Rad, um den Radius zu ändern, und stelle die Stärke im Werkzeugfeld ein.

![Der Modus Höhen](pictures/de/mode-heights.jpg)

Der Modus **Klippen** (Taste K) zeichnet Klippen: Absätze, die nichts überquert, mit einer Felswand entlang. **Küste als Klippe** macht aus einem Ufer eine Klippe.
Klippen, die du zeichnest, nehmen Kopieren, Drehen und Spiegeln mit.

![Der Modus Klippen](pictures/de/mode-cliffs.jpg)

### 3. Den Boden bemalen und Objekte setzen

Öffne den Abschnitt **Texturen** der Objektliste, wähle eine Textur und **fülle** (Taste F) das Land damit; das Füllen endet an der Küste, an Klippen und am
Rand einer Auswahl. Der Boden, auf dem eine Textur Bauen erlaubt, macht die Bauplätze, also wähle mit Bedacht und sieh dir die Überlagerung Ansicht, Bauplätze an
(siehe Überlagerungen).

![Der Modus Füllen](pictures/de/mode-fill.jpg)

Dann setze Bäume, Steine, Bodenschätze und Tiere: wähle einen Eintrag und klicke mit **Hinzufügen** (Taste A); mit gehaltener Taste setzt du entlang des Weges.
Mit **Pinsel** (Taste B) malst du viele Objekte auf einmal: ein Pinsel ist ein Rezept, zum Beispiel „Wald“ oder „Golderz auf Fels“.

![Der Modus Hinzufügen](pictures/de/mode-add.jpg)

**Entfernen** (Taste R) nimmt Objekte im Radius weg; **Auswählen** (Taste M) wählt ein Rechteck von Feldern für spätere Werkzeuge, für die Bearbeitungsdialoge
und für Kopieren.

### 4. Mit Pinseln malen

Wähle den Reiter **Pinsel**, einen Pinsel und den Modus Pinsel; die linke Taste malt, die rechte nimmt weg, was der Pinsel malt,
und Radius und Wahrscheinlichkeit des Werkzeugs bestimmen, wie viel. Ein Pinsel hat Kategorien (Bäume, Steine, Bodenschätze, ...); jede Kategorie hat eine
Stärke, den Anteil der Plätze im Kreis, die einen ihrer Einträge bekommen, und jeder Eintrag hat ein Gewicht gegenüber den anderen Einträgen seiner Kategorie.

Die Pinselliste ist in Gruppen geordnet, jede nach Namen sortiert: zuerst die Pinsel, die das Spiel mitbringt (Boden, Felsen und Steine, Tiere,
Wälder und Bäume, Wasser und Küste, Wiesen und Pflanzen), dann die Pinsel der Mods und deine eigenen. Das **Biom** oben
zeigt nur die Pinsel dieser Landschaft, dasselbe Biom wie im Reiter Objekte, und das Suchfeld findet einen Pinsel nach Name oder Gruppe.

![Der Modus Pinsel](pictures/de/mode-brushes.jpg)

Der **Pinseleditor** (**Bearbeiten, Pinseleditor**, Strg + B, oder die Schaltfläche **Pinseleditor...** im Werkzeugfeld) ändert Pinsel und macht neue. Links: die Pinselliste; **Neu** macht einen Pinsel,
**Duplizieren** kopiert einen, **Löschen** löscht einen eigenen. Dein Pinsel heißt nach seinem Namen: benenne „Neuer Pinsel“ in „Pilze“ um, und seine
Datei in deinem Benutzerordner wird zu `user.pilze.xml`. Mitte: sein Name, seine **Gruppe** (eine aus dem Menü daneben wählen oder eine neue eintippen;
leer stellt ihn zu deinen Pinseln) und was der gewählte Pinsel malt, mit einer Stärke je Kategorie
und einem Gewicht je Eintrag (ein Regler und eine Zahl, dazu der Anteil des Eintrags an seiner Kategorie). Rechts: der Baum der Objekte; zieh einen Eintrag auf den Pinsel,
klicke ihn doppelt an oder drücke **Zum Pinsel hinzufügen**. Die Änderungen gelten sofort und werden kurz danach in deinem Benutzerordner gespeichert. Ein Pinsel
des Spiels oder eines Mods wird nicht verändert: deine erste Änderung legt deine eigene Kopie unter seinem Namen an, und **Zurücksetzen** bringt seinen zurück.

![Der Pinseleditor](pictures/de/brush-editor.jpg)

### 5. Die Startpositionen setzen

Im Modus **Startpositionen** (Taste S) setzt ein Linksklick die Startposition des nächsten Spielers (dort wird das Hauptquartier dieses Spielers stehen), und
ein Klick auf eine wählt sie; die rechte Taste entfernt eine. Im Werkzeugfeld stellst du je Startposition ein: Spielernummer und Farbe, **wer von hier aus spielt**
(geschlossen, Computer, Mensch), die **KI-Stärke** und das **Volk**. Ein freies Spiel lässt den Spieler neu wählen, eine Kampagnenkarte benutzt die Einstellungen. Das
Volk muss festgelegt sein, bevor du Gebäude dieses Spielers setzt.

![Der Modus Startpositionen](pictures/de/mode-starts.jpg)

Eine Startposition auf Wasser oder auf einem blockierten Feld wird abgelehnt. Gib jeder Startposition Platz zum Bauen: sieh dir **Ansicht, Bauplätze** an.

### 6. Häfen und Schiffsrouten

Schiffe fahren auf Routen zwischen Häfen. Setze zuerst die Häfen, im Modus **Häfen** (Taste P): ein Klick setzt einen Hafen an seiner Flagge, die rechte Taste
entfernt ihn mit seinen Routen. **Ausrichtung** legt fest, wohin der Hafen aufs Meer blickt (zum nächsten tiefen Wasser, wenn du es auf automatisch lässt). Der Mauszeiger sagt, warum ein Hafen
dort nicht stehen kann.

![Der Modus Häfen](pictures/de/mode-harbours.jpg)

Dann verbinde sie mit dem Modus **Routen** (Taste T): klicke auf einen blauen Bojenplatz eines Hafens, dann auf einen eines anderen Hafens; die Route findet ihren Weg durchs Wasser.
Klicke eine Boje an, um eine Route zu wählen, und zieh ihre Linie, um sie zu formen; die rechte Taste auf einer Boje entfernt die Route. Die Schaltfläche **Alle Häfen verbinden**
legt zwischen je zwei Häfen am selben Wasser, die noch keine Route verbindet, eine Route an, die nächsten zuerst, in einem Schritt, den du rückgängig machen kannst.
**Alle Wege neu berechnen** legt jede Route zwischen ihren Bojen neu, alle zusammen wie der DnG-Kartenkonverter: keine zwei Routen teilen eine Zelle,
Richtungswechsel kosten, leere Bojenplätze drängen keine Route ab, und blockierende Doodads und Spawnpunkte im Wasser zählen als Land. Findet eine Route keinen Weg, ändert sich nichts.
Einen Hafen, den keine Route erreicht, meldet **Werkzeuge, Karte prüfen**.

![Der Modus Routen](pictures/de/mode-routes.jpg)

### 7. Die Karte fair machen

Eine Mehrspielerkarte ist fair, wenn jeder Spieler gleich anfängt. Baue das Land für **einen** Spieler und lass den Editor es kopieren:
**Bearbeiten, Karte spiegeln** (Taste I) wählt den Modus **Spiegeln**. Wähle eine Symmetrie (links und rechts, oben und unten, eine halbe Drehung, vier Viertel, die schrägen
Linien), klicke einen blauen Teil des Bildes an, um seine Kopie ein- oder auszuschalten, und klicke den weißen Teil an (oder drücke Enter), um anzuwenden: das Land, die Objekte,
die Startpositionen, die Häfen und Schiffsrouten und die Umgebungszonen werden kopiert. Die rechte Taste macht einen anderen Teil zum Original.
**Naht glätten** gleicht die Höhen entlang der Grenze zwischen dem Original und seinen Kopien an. Siehe das Kapitel zu Spiegeln und Drehen.

![Der Modus Spiegeln](pictures/de/mode-mirror.jpg)

### 8. Umgebung, Wetter und Wasser

**Bearbeiten, Umgebung** legt Himmel, Licht, Nebel und Farben der Karte fest, macht Zonen, die sie in einem Gebiet ändern, und fügt Wasserfarbe, Wetter und eine
Tageszeit hinzu. **Bearbeiten, Wasser-Shader** wählt das Aussehen des Wassers. Siehe das Kapitel zur Umgebung.

![Der Dialog Umgebung](pictures/de/environment.jpg)

### 9. Prüfen, ausprobieren, speichern

**Werkzeuge, Karte prüfen** listet auf, was nicht stimmt (keine Startpositionen, ein Hafen, den kein Schiff erreicht, eine Startposition auf Wasser, ...); ein Klick auf eine Zeile zeigt die
Stelle. **Datei, Probespiel** (F5) startet die Karte sofort als freies Spiel, ohne sie zu speichern, und **Datei, Probespiel mit Einstellungen** (Umschalt + F5) zeigt zuerst
die Einstellungen des freien Spiels, wo du die Spieler, ihre Völker, Farben und Teams, die Startressourcen und die Siegbedingung wählst. Wenn du die
Partie verlässt, bist du wieder im Editor, wo du warst. **Datei, Speichern** (Strg + S) schreibt die Karte in deinen Benutzerordner.

![Probespiel mit Einstellungen](pictures/de/test-play-setup.jpg)

## Die Menüs

### Datei

| Eintrag | Was er tut |
|---|---|
| Neu | Eine neue, leere Karte: Name, Größe, Bodentextur und Höhe. |
| Öffnen | Eine Karte des Spiels oder eine eigene. Fragt vorher nach ungespeicherten Änderungen. |
| Ordner der eigenen Karten öffnen | Öffnet den Ordner, in dem deine Karten gespeichert werden, um Karten hinein- und herauszukopieren. |
| DnG-Karte importieren | Wandelt eine Karte aus dem Editor von *Die Siedler II: Die nächste Generation* (10th Anniversary) in eine neue Karte um (siehe Importieren). |
| Kartenformat festlegen | **Remake** oder **Original**: welche Dateien Speichern schreibt (siehe Speichern). |
| Speichern, Speichern unter | Schreibt die Karte (Strg + S, Strg + Umschalt + S). |
| Karte rendern | Ein Bild der ganzen Karte von oben, in einer Größe, die du wählst; die angezeigten Überlagerungen lassen sich mitzeichnen. |
| Probespiel | Die Karte sofort als freies Spiel (F5). |
| Probespiel mit Einstellungen | Zuerst die Einstellungen des freien Spiels (Umschalt + F5). |
| die vier zuletzt geöffneten Karten | Eine Abkürzung zu jeder. |
| Editor verlassen | Zurück ins Hauptmenü; fragt vorher nach ungespeicherten Änderungen. |

### Erzeugen

| Eintrag | Was er tut |
|---|---|
| Einstellungen | Den Generator wählen und seine Parameter einstellen; Vorlagen behalten deine Einstellungen. |
| Karte erzeugen | Macht eine Karte aus den Einstellungen: auf der offenen Karte (innerhalb von **Wo**, ein einziger Schritt zum Rückgängigmachen) oder als neue Karte in einer Größe, die du wählst. |
| Höhenkarte anwenden | Die Höhen des Bodens aus einem grauen Bild: Schwarz ist die niedrigste Höhe, Weiß die höchste. Ein Bild in der Größe der Eckpunkte der Karte wird Pixel für Pixel benutzt, eine andere Größe wird umgerechnet. |

![Erzeugen: die Einstellungen](pictures/de/generate-settings.jpg)

Der Editor hat zwei Generatoren. **Rauschgelände** macht Höhen aus Perlin-Rauschen (oder ändert die Höhen mit Bruchlinien, FBM-Rauschen oder Multifraktal-Rauschen). **Infomap** nimmt die Höhen aus dem Blaukanal eines Bildes und den Boden und die Objekte aus einem zweiten Bild
aus Farben: Rot, Gelb und Magenta sind Fels mit Kohle, Gold und Eisenerz, Blau sind Steine, Grün sind Bäume und Weiß sind Startpositionen. Ein Mod kann weitere Generatoren hinzufügen.

![Karte erzeugen](pictures/de/generate-map.jpg)

![Höhenkarte anwenden](pictures/de/heightmap.jpg)

### Bearbeiten

| Eintrag | Was er tut |
|---|---|
| Rückgängig, Wiederholen | Strg + Z und Strg + Y: jede Änderung lässt sich rückgängig machen, einen Strich nach dem anderen. |
| Ausgewählte Objekte löschen | Nimmt die Objekte auf den ausgewählten Feldern weg (Entf). |
| Umgebung | Himmel, Licht, Farben, Nebel, Zonen, Wasserfarbe, Wetter, Tageszeit. |
| Pinseleditor | Die Pinsel (Strg + B). |
| Karte spiegeln | Der Modus Spiegeln. |
| Kartengröße ändern | Eine neue Größe für die Karte. |
| Wasser-Shader | Das Aussehen des Wassers. |
| Opferungen und Startwaren | Was die Tempel jedes Volkes anbieten und womit sein Hauptquartier beginnt. |
| Mods dieser Karte, Skripte | Mods und C#-Skripte, die mit der Karte kommen (siehe das Kapitel dazu). |
| Objekte tauschen | Eine Textur oder Objektart über die ganze Karte durch eine andere ersetzt. |
| Logik-Editor | Regeln, die Felder finden und ändern. |
| Vorlage des Logik-Editors anwenden | Führt eine gespeicherte Regel sofort aus. |

Die Dialoge der Menüs Bearbeiten und Erzeugen haben einiges gemeinsam: **Vorlage** behält die Einstellungen des Dialogs unter einem Namen; **Wo** sagt, ob der Dialog auf der ganzen Karte oder auf der Auswahl arbeitet; **Sammeln** zeigt auf der Karte die Stellen, die
**Anwenden** ändern würde, noch bevor du anwendest; und jedes **Anwenden** ist ein Schritt, den du rückgängig machen kannst.

### Ansicht

| Eintrag | Was er zeigt |
|---|---|
| Symbolleiste | Wo die Symbolleiste steht: waagerecht, aus, senkrecht vor oder hinter der Objektliste. |
| Aussehen | Das Aussehen des Spiels oder das schlichte Aussehen. |
| Statusleiste, Objektliste, Minikarte | Diese Teile des Bildschirms zeigen oder verbergen. |
| Überlagerungen | Startpositionen, Umgebungsgeräusche, Gesperrte Höhen, Bodenschätze, Bauplätze, Logisches Raster, Feines Raster, Tiere, Geisterobjekt, Nebel, Überlagerungen durch die Hügel. Siehe das Kapitel zu den Überlagerungen. |
| Vorkommen, Dekoration, Blockierende Dekoration, Höhlen | Diese Objekte selbst: schalte eine Art aus, um den Boden darunter zu sehen. Die Werkzeuge erreichen ein verborgenes Objekt weiterhin. |
| Kartendaten | Ein Fenster mit den Ebenen dessen, was die Karte speichert, und den Daten des Feldes unter dem Mauszeiger. |

Die Überlagerungen, die du einschaltest, die Bereiche, die du zeigst, und die Optionen jedes Modus bleiben zwischen den Sitzungen erhalten.

![Die Symbolleiste senkrecht vor der Objektliste](pictures/de/toolbar-upright.jpg)

### Werkzeuge

| Eintrag | Was er tut |
|---|---|
| Karte prüfen | Die Probleme der Karte (siehe Karte prüfen). |
| Spielgeschwindigkeit | Die Geschwindigkeit der Spieluhr für das Probespiel: das 0,1- bis 10-fache. |
| Rastereinstellung | Das Raster, auf dem die Werkzeuge arbeiten: das logische Raster der Felder oder das feine Raster der Eckpunkte. Noch nicht verfügbar: der Eintrag ist ausgegraut. |
| System-Mauszeiger | Zwischen dem Mauszeiger des Systems und dem des Spiels umschalten. |
| Statistik | Die Karte in Zahlen: Land und Wasser, Bodenschätze, Vorkommen, Dekoration, Tiere, Texturen, Bauplätze, Höhen mit einem Diagramm. |

![Statistik](pictures/de/statistics.jpg)

### Gehe zu

**Kartenmitte**, **Spieler 1**, **Spieler 2**, ... (ein Eintrag je Startposition) und die **benannten Punkte** nach Namen: die Ansicht geht dorthin.

### Hilfe

**Handbuch** (F1) öffnet dieses Handbuch in deinem Browser, in der Sprache des Spiels. **Tasten und Maustasten** zeigt die belegten Tasten.

![Das Fenster der Tasten und Maustasten](pictures/de/keys.jpg)

## Die Modi

Jeder Modus hat eine Taste (sie steht im Hinweistext seines Symbols), und das Werkzeugfeld zeigt seine Optionen und die Tasten der Maus. Die linke Taste benutzt immer das Werkzeug des Modus;
die rechte Taste tut das Gegenteil oder eine zweite Aktion. **Strg + Mausrad** ändert den Radius.

### Hinzufügen (A)

Setzt den gewählten Eintrag der Objektliste. **Links**: setzen; **Umschalt + links**: übernehmen, was dort liegt (der Eintrag wird gewählt, ein Bodenschatz behält seine Menge);
**rechts**: die gewählte Art entfernen; **Umschalt + Mausrad**: das Objekt unter dem Mauszeiger drehen (Vorkommen, Dekoration, Höhlen und Tiere haben eine eigene Richtung).
Optionen: der Radius, die Menge eines Bodenschatzes, die Wahrscheinlichkeit und **Ersetzen erlauben** (das neue Objekt darf den Platz eines vorhandenen einnehmen).
Bäume, Steine und Tiere kommen nicht auf eine gesperrte Textur, eine Klippe oder ins Wasser, ein Baum nicht dorthin, wo er an der Küste im Meer stünde;
Dekoration kommt überall hin, auch ins Wasser.
Gebäude, Schiffe und Truhen gehören dem in der Liste gewählten Spieler; der Mauszeiger zeigt die Felder, die ein Gebäude einnimmt, rot dort, wo es nicht stehen darf, und die Statusleiste sagt, warum.

### Entfernen (R)

Entfernt die Objekte im Radius (mit gehaltener Taste entlang des Weges).

![Der Modus Entfernen](pictures/de/mode-remove.jpg)

### Höhen (H)

**Links** hebt an, **rechts** senkt ab, die **Leertaste** glättet, solange sie gehalten wird, **Umschalt** oder **Strg** machen es schneller. Radius und Stärke im Werkzeugfeld.
Neben einer gezeichneten Klippe glättet sie jede Seite für sich, so behält die Klippe ihre Stufe.

### Klippen (K)

**Klippe setzen** zeichnet eine Klippe entlang des Striches, **Klippe entfernen** nimmt sie weg; die linke Taste benutzt das gewählte Werkzeug, die rechte das andere.
**Küste als Klippe** macht das Ufer zur Klippe. **Klippen halten Werkzeuge auf** lässt die anderen Werkzeuge an einer Klippe enden.
**Radius des Radierers** sagt, wie weit **Klippe entfernen** reicht; bei 0 (wie zu Beginn) nimmt es nur die eine Kante, die dem Mauszeiger am nächsten ist. Er gehört dem Klippen-Modus allein und ändert den Radius der anderen Werkzeuge nicht.

### Pinsel (B)

Malt den gewählten Pinsel. **Links**: malen; **rechts**: wegnehmen, was der Pinsel malt. Ein Pinsel malt entweder *über den Kreis verteilt* (die Art des Remakes) oder mit *der Streuung des Originals*
(die Zahl eines Objekts ist die Chance, dass es ausgelassen wird, und der Abstand sagt, wie weit Objekte auseinanderstehen). Siehe den Pinseleditor oben.

### Kopieren (C)

Kopiert ein Stück der Karte. Der erste Linksklick kopiert, was unter dem Sechseck liegt (dem Radius); die nächsten Linksklicks setzen die Kopie ab; die rechte Taste verwirft sie.

![Der Modus Kopieren](pictures/de/mode-copy.jpg)

Das Werkzeugfeld sagt, **was kopiert wird**: öffne eine Ebene (Texturen, Vorkommen, Tiere, Dekoration, blockierende Dekoration, Rohstoffe, Umgebungsgeräusche, Höhlen, die **gezeichneten Klippen**), um ihre Arten einzeln zu wählen.
Das Feld bietet außerdem **Vorhandenes ersetzen**, Spiegeln in x oder y und **Höhe** (aus, kopieren, addieren, abziehen). **Gebäude und Schiffe für** sagt, wem sie gehören werden:
ihrem eigenen Spieler oder dem der nächsten Startposition. Eine Kopie lässt sich unter einem Namen behalten, und die Einfüge-Vorgaben des Original-Editors gibt es auch.

### Füllen (F)

Füllt die verbundenen Felder mit dem gewählten Eintrag: eine Bodentextur, Bodenschätze, Bäume. Es endet an der Küste, an Klippen und am Rand der Auswahl.
**Textur prüfen** lässt das Füllen innerhalb der Textur bleiben, mit der es begann.

### Auswählen (M)

Zieh ein Rechteck, um Felder auszuwählen; **Umschalt** fügt hinzu, **Strg** zieht ab, **Alt + Klick** wählt die Felder mit derselben Textur; **Esc** leert die Auswahl. Eine Auswahl begrenzt Füllen und das
**Wo** der Dialoge, und **Entf** entfernt die Objekte darauf.

![Der Modus Auswählen](pictures/de/mode-select.jpg)

### Startpositionen (S), Häfen (P), Routen (T)

Siehe die erste Karte oben. Die **Ausrichtung** eines Hafens dreht ihn zum Meer; Routen werden von Boje zu Boje gezeichnet.

### Drehen (O) und Spiegeln (I)

Beide machen Kopien eines Teils der Karte für mehr Spieler, und beide nehmen die gezeichneten Klippen mit.

**Drehen** dreht einen Teil: klicke, um den Mittelpunkt zu setzen, dreh das weiße Dreieck mit der Maus und klicke, um es festzuhalten, klicke blaue Dreiecke an, um ihre Kopien
ein- oder auszuschalten, und klicke dann das weiße Dreieck an oder drücke Enter, um es auf die blauen zu kopieren. Die Wahl **Spieler** (sechs oder drei) sagt, wie viele
Dreiecke die Karte hat, und *Kopien gedreht um* nennt die Drehungen.

![Der Modus Drehen](pictures/de/mode-rotate.jpg)

**Spiegeln** arbeitet auf zwei Arten, die unter **Was geschieht** gewählt werden:

* **Die Karte fair machen** kopiert einen Teil auf die anderen. Wähle eine **Symmetrie** aus der Schnellwahl (links | rechts, oben | unten, halbe Drehung, Viertel, eine schräge Linie, schräge Viertel)
  oder über ihre Zeilen: die Zahl der **Spieler** (2 bis 6), ob die Kopien **gespiegelt oder gedreht** werden, und den Winkel der **Linien**. Fünf Spieler
  werden um 72° gedreht, was das Raster nicht genau kann: jeder kopierte Ort nimmt die nächste Zelle, und die Ecken, die eine gedrehte Kopie nicht erreicht, bleiben, wie sie sind. Die Linie
  muss auf dem Raster der Felder liegen: der Dialog bietet die Möglichkeiten an, die passen, und empfiehlt die, die auf deiner Karte genau ist. Die Tabelle **Spieler** sagt,
  welche Spielernummer jede kopierte Startposition bekommt. Wähle, worauf die Kopie wirkt: Startpositionen, Häfen und Schiffsrouten und die Umgebungszonen.
  **Naht glätten** gleicht die Höhen über so viele Zellen zu beiden Seiten der Grenze zwischen dem Original und seinen Kopien an, damit keine Stufe zu sehen ist.
* **Einen Teil wenden** nimmt ein Rechteck von Feldern, wendet es von links nach rechts und/oder von oben nach unten und setzt es an seinen Platz zurück oder an eine andere Stelle.

### Zonen

Der Modus der Zonen des Dialogs Umgebung: zieh eine Zone oder ihre Kreise; ein Klick auf einen freien Platz macht eine neue Zone; zieh das Ende der Sonne, um das Licht einzustellen. Er öffnet sich von selbst, wenn sich der Dialog Umgebung öffnet.

## Dialoge

### Umgebung

![Der Dialog Umgebung](pictures/de/environment.jpg)

Die Umgebung ist der Himmel, das Licht, die Farben und der Nebel der Karte. **Karte (eigene Werte)** enthält die Werte der ganzen Karte; **Zonen** ändern sie in einem Gebiet: eine Zone hat einen Mittelpunkt,
einen inneren Radius, in dem sie ganz gilt, und einen äußeren Radius, in dem sie ausgeblendet wird, in einem linearen Übergang (wie im Original) oder einer weichen Kurve. Eine Zone kann *partiell* sein: sie setzt
nur einige Werte, und der Rest kommt von der Karte. **Sonde** beleuchtet die Karte wie am Mauszeiger, um den Rand einer Zone zu prüfen, ohne die Kamera zu bewegen.

Die Reiter: **Licht** (Lichtrichtung und Lichthöhe, Umgebungslicht, Sonnenlicht, Schattenstärke, Hintergrund- und Nebelfarbe, wo der Nebel beginnt und voll ist, die Himmelskuppel),
**Wasser und Himmel** (eine Wasserfarbe über dem Aussehen des Wassers, Himmel oben, Belichtung und die Sonnenscheibe), **Wetter** (Regen, Schnee und so weiter mit Stärke und Wind, und **Wetterlagen**:
Wetter zu bestimmten Minuten einer Partie, oder zufällige Wetterlagen aus dem Startwert der Partie) und **Tag** (eine Tageszeit: füge die Stunden eines Tages hinzu, jede mit ihrem Licht, ihren Farben und ihrem Nebel; die
Karte geht zwischen zwei Stunden ineinander über). **Minute zeigen** zeigt eine Vorschau des Wetters und der Stunde einer bestimmten Minute einer Partie. **Vorgabe des Spiels übernehmen** übernimmt die Standardumgebung des Spiels.

Im Original-Format nennt eine Zone jeden Wert und geht linear über; was nur das Remake-Format hält, ist ausgegraut, und Speichern lässt es mit einem Hinweis weg.

### Wasser-Shader

![Der Dialog Wasser-Shader](pictures/de/water.jpg)

Eines der Wasserbilder des Spiels: Farben, Wellen, Deckkraft und Spiegelung und wie tief der Boden unter Wasser aussieht. Es wird in beiden Formaten in der Karte gespeichert.

### Opferungen und Startwaren

![Opferungen und Startwaren](pictures/de/tribes.jpg)

Je Volk: welche **Opferungen** seine Tempel auf dieser Karte anbieten (der Tempel zeigt eine begrenzte Anzahl, mit und ohne Forschung) und womit das Hauptquartier **beginnt**. Ein Volk ohne
Startwaren beginnt mit leerem Lager; Karte prüfen warnt davor.

### Kartengröße ändern

![Kartengröße ändern](pictures/de/resize.jpg)

Eine neue Größe für die Karte. Entweder die ganze Karte **anpassen** (die Höhen werden auf Wunsch mitgestreckt, und du wählst, ob Bodenschätze ihre Menge je Feld oder ihre Gesamtmenge behalten und ob
Objekte ihre Anzahl oder ihre Dichte behalten), oder die alte Karte **frei auf die neue Größe stellen**: an eine von neun Stellen oder mit ihrem Mittelpunkt auf einem Feld deiner Wahl, wobei das Land, das rundherum hinzukommt,
einen Boden und eine Höhe bekommt und der Meeresgrund unter Wasser übergeht. Der Dialog listet auf, was der neue Rand abschneidet; Startpositionen, Häfen, Routen,
benannte Punkte und Truhen werden verschoben, und alles, was nicht mehr passt, wird gemeldet. Rückgängig geht über die Größenänderung hinweg zurück.

### Objekte tauschen

![Objekte tauschen](pictures/de/swap.jpg)

Eine Liste von Tauschen, von oben nach unten ausgeführt: **Ersetze** eine Bodentextur oder einen Bodenschatz **durch** einen anderen (oder nimm ihn weg), auf der ganzen Karte oder der Auswahl.
**Sammeln** zeigt die Stellen; **Anwenden** tauscht sie. Vorlagen wie „Schnee zu Wiese“ sind dabei.

### Logik-Editor

![Der Logische Editor](pictures/de/logic.jpg)

Für Änderungen nach Regeln. Eine Regel findet die Stellen, an denen alle ihre **Bedingungen** gelten, und ändert sie durch ihre **Operationen**; die Regeln laufen der Reihe nach an jeder Stelle. Bedingungen: enthält ein Objekt
(einen Baum, Dekoration, ein Tier, ein beliebiges Objekt oder einen Bodenschatz), Rasterzustand (Wasser, Ufer, gesperrt, ...), gerade oder ungerade, in einem Bereich, Wahrscheinlichkeit, Bodentextur, Rohstoff, Neigung, Höhe über dem Wasser,
Entfernung zum Wasser, Ufer, zum Kartenrand, zu einer Startposition, Nachbarn, Rauschen, Gebiet, Platz für ein Objekt. Operationen: die Höhe ändern, setzen, begrenzen, glätten oder mit Rauschen versehen; ein Objekt
entfernen, setzen oder ersetzen; eine Bodentextur oder einen Rohstoff setzen; auswählen. Arbeite auf dem logischen Raster der Felder oder dem feineren Raster der Eckpunkte. **Sammeln** zeigt, was eine Regel findet, in der Farbe der Regel.
Viele fertige Regeln gehören zum Editor (Wald, Steine, mit Gras füllen, Meeresgrund, Fisch und die Regeln des DnG-Editors), unter **Vorlage des Logik-Editors anwenden**.

### Mods dieser Karte und Skripte

Ein Mod kann **mit der Karte** kommen: seine Kopie wird in der Datei der Karte gespeichert, und wer die Karte spielt, hat ihn. Oder die Karte kann ihn **verlangen**: der Spieler muss ihn installieren. **Bearbeiten, Mods dieser Karte** legt
das für jeden Mod fest, den du auf der Karte benutzt, samt den Versionen, die funktionieren; **Karte prüfen** warnt, wenn eine Karte Inhalt eines Mods benutzt, von dem die Spieler nichts erfahren.

![Mods dieser Karte](pictures/de/mods.jpg)

**Bearbeiten, Skripte** gibt der Karte ein Skript in C# für Aufträge, Meldungen und Ereignisse. Seine Dateien gehören zur Karte und werden in einem eigenen Projektordner mit dem Editor deiner Wahl bearbeitet;
**Prüfen** übersetzt sie. Eine Karte mit einem Skript fragt den Spieler, bevor sie es ausführt. Mods und Skripte hält nur das Remake-Format.

![Skripte](pictures/de/scripts.jpg)

### Eigene Texturen und Klänge

Der Abschnitt Texturen hat **Neue Textur** und der Abschnitt Umgebungsgeräusche **Neuer Klang**: ein Bild (das sich nahtlos wiederholt) mit seiner Normalen- und Tiefenkarte, das Relief, die Bodeneigenschaften (Gebäude, Minen,
Schiffsgrund, Bepflanzen, gesperrt) und die Farbe der Minikarte; und ein Klang als Ogg Vorbis oder WAVE mit Reichweite und Lautstärke. Sie werden Teil der Karte, nachdem sie gespeichert und neu geöffnet wurde, und funktionieren nur im Remake-Format.

![Neue Textur](pictures/de/texture.jpg)

## Überlagerungen

Das Menü **Ansicht** zeichnet die Ebenen der Karte über den Boden. Sie zeigen, was der Editor und das Spiel über jede Stelle wissen.

| Überlagerung | Zeigt |
|---|---|
| Startpositionen | Die Startpositionen der Spieler |
| Umgebungsgeräusche | Wo die Geräusche sind und wie weit sie tragen |
| Gesperrte Höhen | Felder, die zu steil zum Bauen oder Gehen sind |
| Bodenschätze | Die Bodenschätze, jeder in seiner Farbe: Salz weiß, Kohle schwarz, Eisenerz rostrot, Gold gelb, Stein grau, Edelsteine blaugrün, Wasser blau, Fisch silberblau |
| Bauplätze | Wo ein Gebäude jeder Größe stehen kann, mit den Gebäudesymbolen des Spiels; blaue Markierungen sind Wasser, das ein Wasserweg überqueren darf |
| Logisches Raster, Feines Raster | Das Raster der Felder (Texturen, Bodenschätze, Vorkommen, ...) und das Raster der Eckpunkte (Höhen, Dekoration) |
| Geisterobjekt | Das Objekt, das Hinzufügen gleich setzen wird, am Mauszeiger |
| Nebel | Der Nebel der Karte |
| Überlagerungen durch die Hügel | Zeichnet die Überlagerungen durch die Hügel statt auf ihnen |

![Bauplätze](pictures/de/overlay-buildingspots.jpg)

![Bodenschätze](pictures/de/overlay-resources.jpg)

![Startpositionen und das logische Raster](pictures/de/overlay-starts.jpg)

Die Arten von Objekten **Vorkommen**, **Dekoration**, **Blockierende Dekoration** und **Höhlen** (und **Tiere**) werden standardmäßig gezeigt: schalte eine aus, um den Boden darunter zu sehen oder um auszuwählen, was übrig bleibt.

![Ohne die Vorkommen](pictures/de/overlay-deposits.jpg)

**Kartendaten** öffnet ein Fenster mit den Ebenen dessen, was die Karte speichert: die Rasterbits, Bodenschätze, Vorkommen, Dekoration, Tiere und ihre Streifgebiete, Spawnpunkte, Schiffsrouten, Häfen mit ihren Ausgängen und Anlegern, Startpositionen, Truhenplätze,
Umgebungsgeräusche, Kontinente und Geländemuster, mit einer Legende und allem, was die Karte über das Feld unter dem Mauszeiger weiß.

![Kartendaten](pictures/de/map-data.jpg)

## Karte prüfen

**Werkzeuge, Karte prüfen** geht die Karte durch und listet die Probleme auf, jede Zeile ein Fehler (rot), eine Warnung (gelb) oder ein Hinweis (blau); ein Klick auf eine Zeile bringt die Ansicht dorthin und markiert die Stelle auf der Karte.
Zuerst frischt es die Bodeneigenschaften (Bauen, Bergbau, Schiffsgrund) der Felder auf, deren Textur etwas anderes sagt; das ist ein Schritt, den Rückgängig zurücknimmt. Die Prüfungen umfassen:

* Startpositionen: keine, mehr als das Spiel Spieler gibt, zwei auf einem Feld, auf Wasser, auf einem blockierten Feld, ohne Platz für das Hauptquartier oder auf verschiedenen Landmassen;
* Völker: keine Startwaren und keine Opferungen für ein Volk;
* Häfen: ein Hafen ohne Ausgang, ohne Route dorthin oder mit einer Route, die einen Hafen nennt, den die Karte nicht hat;
* Vorkommen und Tiere im Wasser, an der Küste unter Wasser, auf einer Klippe oder auf einer gesperrten Textur, Tiere auf anderen blockierten Feldern,
  Truhenplätze im Wasser (Dekoration darf überall stehen, auch im Wasser);
* Gebäude, Schiffe und Truhen, die nicht mehr zum Boden passen, nicht auf dem Land ihres Spielers stehen oder zu einem Spieler ohne Startposition gehören;
* Mods und Skripte und Teile der Karte von Mods, die nicht geladen sind;
* im Original-Format die eigenen Regeln des Originalspiels (Namen, Kennung, die Vorschaudatei, der Kennungszähler, ...).

Karte prüfen ändert von sich aus nichts. Ein Problem, das es beheben kann (ein falsch stehendes Vorkommen oder Tier: entfernen), hat ein Kästchen davor:
hake die zu behebenden an oder drücke **Alle anhaken**, dann **Beheben**. Die angehakten Probleme werden in einem Schritt behoben, den Rückgängig
zurücknimmt, und die Karte wird erneut geprüft. Der Editor selbst entfernt nie einen Baum oder ein Tier, das nach einer gemalten Textur oder
geänderten Höhen nicht mehr zum Boden passt: dafür ist Karte prüfen da.

![Karte prüfen](pictures/de/check.jpg)

## Speichern: das Remake- und das Original-Format

Eine Karte hat ein **Format**, das unter **Datei, Kartenformat festlegen** gewählt wird:

* **Remake**: die Karte wird als Remake-Kartenpaket (`.sadkmap`) im Ordner `maps` des Benutzerordners gespeichert und enthält alles, was der Editor bietet: Gebäude, Schiffe und Truhen, benannte Punkte und Richtungen, eigene Texturen und Klänge, die Zusätze der Umgebung,
  Mods und C#-Skripte. Nur das Remake spielt sie. Eine gespeicherte Karte mit dem Namen einer Spielkarte tritt an deren Stelle, bis du die Datei löschst.
* **Original**: Speichern schreibt das Paket und außerdem die Dateien des Originalspiels derselben Karte (`.s2m`, `.bin`, `.bmp`, `.lua`) in den Ordner `maps/original/<Name>/`, zum Hineinkopieren in den Kartenordner des Originalspiels. Was nur das Remake-Format hält,
  bleibt weg, mit einem Hinweis für jedes; der Dialog zeigt, was damit geschieht: eine Textur oder ein Objekt, das nur ein Mod bringt, wird durch eines des Grundspiels ersetzt, das du wählst.

![Kartenformat festlegen](pictures/de/format.jpg)

Unter Original ergänzt Karte prüfen die Regeln des Originalspiels: der Name darf keinen Punkt enthalten und ist in der Länge begrenzt, eine Karte mit mehreren Startpositionen sollte mit `MP_` beginnen, um in der
Mehrspielerlobby zu erscheinen, die Umgebung der Karte findet das Original nur unterhalb seines Datenordners, und so weiter.

### Eine DnG-Karte importieren

**Datei, DnG-Karte importieren** wandelt eine Karte aus dem Editor von *Die Siedler II: Die nächste Generation* (10th Anniversary) in eine neue Karte im Editor um, noch nicht gespeichert. Ein Bericht listet auf, was umgewandelt wurde, was getauscht wurde (zum Beispiel
die Objekte eines Volkes) und was weggelassen wurde und warum. Eine DnG-Karte nennt Dinge, die AdK nicht hat: **Bearbeiten, Objekte tauschen** bietet Vorlagen dafür (Gold zu Edelsteinen, Granit zu Salz).

## Tasten und Maustasten

| Tasten | Was sie tun |
|---|---|
| `Strg + S`, `Strg + Umschalt + S` | Speichern, Speichern unter |
| `Strg + Z`, `Strg + Y` | Rückgängig, Wiederholen |
| `Strg + B` | Der Pinseleditor |
| `Entf` | Die ausgewählten Objekte löschen |
| `F5`, `Umschalt + F5` | Probespiel, Probespiel mit Einstellungen |
| `F1` | Dieses Handbuch |
| `A` `R` `H` `K` `B` `C` `F` `M` `S` `O` `I` `P` `T` | Die Modi: Hinzufügen, Entfernen, Höhen, Klippen, Pinsel, Kopieren, Füllen, Auswählen, Startpositionen, Drehen, Spiegeln, Häfen, Routen |
| `Leertaste` | In Höhen: glätten, solange sie gehalten wird |
| `Esc` | In Auswählen: die Auswahl leeren |
| `Enter` | In Drehen und Spiegeln: anwenden |

| Maus | Was sie tut |
|---|---|
| Linke Taste | Das Werkzeug des Modus |
| Rechte Taste | Die zweite Aktion des Modus (das Werkzeugfeld sagt, welche) |
| Mittlere Taste, ziehen | Verschiebt die Ansicht |
| Umschalt + mittlere Taste, ziehen | Dreht und neigt die Ansicht |
| Mausrad | Zoomt |
| Strg + Mausrad | Der Radius des Werkzeugs |
| Umschalt + Mausrad | In Hinzufügen: dreht das Objekt unter dem Mauszeiger |
| Rechte Taste auf der Statusleiste | Wählt ihre Felder |

Welche Tasten und Maustasten belegt sind, siehst du jederzeit unter **Hilfe, Tasten und Maustasten**; es listet auf, was wirklich belegt ist, und bleibt deshalb richtig, wenn du oder ein Mod eine Taste ändert.

## Tipps

* Speichere oft und gib der Karte früh einen Namen: **Speichern** ist eine einzige Taste. Rückgängig geht weit zurück, aber eine Karte, die du neu geöffnet hast, beginnt ohne Verlauf.
* Spiele die Karte oft zur Probe. **F5** dauert eine Sekunde.
* Sieh dir **Bauplätze** und **Gesperrte Höhen** an, während du das Land um die Startpositionen formst: ein Spieler braucht ebenen Boden für große Gebäude und Berge für Minen.
* Setze die Startpositionen für eine faire Karte, bevor du spiegelst, und gib jedem Spieler einen Berg mit Kohle und Erz und Küste, wenn die Karte Schiffe hat.
* Benutze **Sammeln** in den Dialogen vor **Anwenden**: es zeigt, was eine Regel oder ein Tausch ändern würde.
* Soll eine Karte für jeden Spieler gleich aussehen, spiegle sie mit **Naht glätten** auf ein paar Zellen und lass **Karte prüfen** laufen.
