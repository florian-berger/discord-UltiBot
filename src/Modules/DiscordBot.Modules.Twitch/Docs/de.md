Veröffentlicht eine Benachrichtigung in einem Kanal deiner Wahl, wenn ein Streamer auf Twitch live geht.

## Auf der Website

1. Öffne deinen Server im Dashboard und wähle **Twitch**.
2. Klicke auf **Streamer hinzufügen**, gib den Namen oder die Adresse des Twitch-Kanals ein und wähle einen Kanal in Discord.
3. Wenn du möchtest, wähle auch Rollen, die benachrichtigt werden, und schreibe einen eigenen Text.

Mit **Testbenachrichtigung senden** siehst du, wie die Nachrichten aussehen. Tests benachrichtigen niemanden.

## In Discord

`/twitch add` fügt einen Streamer hinzu, `/twitch list` zeigt alle und `/twitch remove` entfernt einen. Ohne Angabe eines Kanals erscheinen Benachrichtigungen im aktuellen Kanal.

## Die Nachricht

Sie zeigt den Titel des Streams, die Kategorie, ein Vorschaubild und einen Button zum Ansehen. Darüber steht der Text „… ist jetzt live auf Twitch!“ oder dein eigener Text mit bis zu 1.000 Zeichen.

## Rollen benachrichtigen

Bis zu 10 Rollen können benachrichtigt werden. Wähle sie auf der Website oder in Discord mit dem Parameter `roles`: `/twitch add streamer: … roles: @Mitglieder @Events`.

- Du kannst nur Rollen wählen, die du in dem Kanal selbst erwähnen kannst. Für `@everyone` und Rollen, die nicht alle erwähnen dürfen, brauchen du und der Bot die Berechtigung *Erwähne @everyone, @here und alle Rollen*.
- Erwähnungen in deinem eigenen Text benachrichtigen niemanden. Verwende dafür die Rollen.

## So funktioniert es

- Streamer werden etwa jede Minute geprüft. Auch Twitch selbst braucht einen Moment, bis es einen neuen Stream meldet. Die Benachrichtigung erscheint daher meist innerhalb weniger Minuten.
- Für jeden Stream gibt es eine Benachrichtigung. Wird ein Stream unterbrochen und innerhalb von 10 Minuten fortgesetzt, gibt es keine zweite.
- Ist ein Streamer beim Hinzufügen bereits live, erscheint erst der nächste Stream. Dasselbe gilt nach **Fortsetzen** und nach dem Einschalten des Moduls.
- War der Bot beim Start eines Streams offline, holt er die Benachrichtigung nach, aber nur in der ersten Stunde des Streams.
- Ein Server kann bis zu {{twitch_max_streamers_per_guild}} Streamer haben. Derselbe Streamer kann in mehreren Kanälen erscheinen.

## Wenn etwas nicht funktioniert

- **Der Bot kann nicht in den Kanal schreiben:** Die Liste zeigt den Grund. Der Bot versucht es in der ersten Stunde eines Streams alle 10 Minuten erneut. Sobald die Berechtigungen stimmen, funktioniert alles von selbst wieder.
- **Ein Streamer wird nicht gefunden:** Manche Streamer zeigen ihren Namen in einer anderen Schrift. Verwende dann den Namen aus der Adresse des Kanals.
- **Twitch ist nicht erreichbar:** Die Seite zeigt einen Hinweis. Der Bot versucht es weiter jede Minute.

## Gut zu wissen

- Du kannst nur Kanäle wählen, in die du selbst schreiben kannst. Streamer in Kanälen, die du nicht sehen kannst, werden ohne den Namen des Kanals aufgelistet.
- Ändert ein Streamer seinen Namen auf Twitch, gehen die Benachrichtigungen weiter.
