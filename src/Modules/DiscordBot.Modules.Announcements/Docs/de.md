Veröffentliche Ankündigungen als übersichtlich gestaltete Nachrichten, sogenannte Embeds. Als Autor erscheinen dein Name und dein Bild auf diesem Server.

## Auf der Website

1. Öffne deinen Server im Dashboard und wähle **Ankündigungen**.
2. Wähle einen Kanal und schreibe einen Titel und einen Text. Die Vorschau zeigt ungefähr, wie die Nachricht in Discord aussehen wird.
3. Klicke auf **Senden** und bestätige.

Unter dem Formular siehst du frühere Ankündigungen mit einem Link zur jeweiligen Nachricht. Ankündigungen in Kanälen, die du nicht sehen kannst, fehlen dort. Einträge werden nach {{announcements_retention_days}} Tagen gelöscht; die Nachrichten in Discord bleiben.

## In Discord

`/announce` öffnet ein Formular mit denselben Feldern. Ohne Angabe eines Kanals erscheint die Ankündigung im aktuellen Kanal. Stimmt etwas mit deinen Eingaben nicht, öffnet **Erneut bearbeiten** das Formular bis zu 15 Minuten lang wieder mit deinem Text.

## Felder

| Feld | Regeln |
|---|---|
| Rollen | Optional, bis zu 10. Nur diese Rollen werden benachrichtigt |
| Titel | Bis zu 256 Zeichen |
| Text | Bis zu 4.000 Zeichen. Formatierungen von Discord wie `**fett**` und Listen funktionieren |
| Link | Optional. Macht den Titel anklickbar |
| Thumbnail-URL | Optionale Adresse eines Bildes, die mit `https://` beginnt. Es erscheint klein oben rechts |
| Farbe | Optionale Farbe des Balkens am linken Rand, zum Beispiel `#5865F2` |

## Gut zu wissen

- Du kannst nur in Kanälen veröffentlichen, in denen du selbst schreiben darfst.
- Erwähnungen im Text benachrichtigen niemanden. Um Rollen zu benachrichtigen, wähle sie auf der Website aus oder nutze in Discord den Parameter `roles`: `/announce roles: @Mitglieder @Events`. Sie werden über der Ankündigung erwähnt.
- Du kannst nur Rollen auswählen, die du in dem Kanal auch selbst erwähnen darfst. Für `@everyone` und Rollen, die nicht jeder erwähnen darf, brauchen du und der Bot die Berechtigung *@everyone, @here und alle Rollen erwähnen*.
- Der Bot ergänzt Bildadressen um eine Zeitangabe, damit Discord kein veraltetes Bild zeigt. Einzelne Server lehnen das ab; du erkennst es daran, dass das Bild in der Vorschau fehlt.
