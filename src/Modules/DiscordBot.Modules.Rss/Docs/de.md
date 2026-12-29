Veröffentlicht neue Einträge von RSS- und Atom-Feeds in einem Kanal deiner Wahl, zum Beispiel von Blogs, Nachrichtenseiten, Podcasts oder YouTube-Kanälen.

## Auf der Website

1. Öffne deinen Server im Dashboard und wähle **RSS-Reader**.
2. Klicke auf **Feed hinzufügen**, gib die Adresse des Feeds ein und wähle einen Kanal. Auf Wunsch wählst du auch Rollen aus, die benachrichtigt werden.
3. Der Bot liest den Feed sofort. Stimmt etwas mit der Adresse nicht, siehst du es gleich.

Vorhandene Einträge werden nicht veröffentlicht, sondern nur neue ab diesem Zeitpunkt. Mit **Neuesten Eintrag als Test senden** siehst du, wie die Nachrichten aussehen.

## In Discord

`/rss add` fügt einen Feed hinzu, `/rss list` zeigt alle Feeds und `/rss remove` entfernt einen. Ohne Angabe eines Kanals erscheinen neue Einträge im aktuellen Kanal.

## Rollen benachrichtigen

Bis zu 10 Rollen können über jeden neuen Eintrag benachrichtigt werden. Wähle sie auf der Website aus oder nutze in Discord den Parameter `roles`: `/rss add url: … roles: @Mitglieder @Events`. Sie werden über dem Eintrag erwähnt.

- Du kannst nur Rollen auswählen, die du in dem Kanal auch selbst erwähnen darfst. Für `@everyone` und Rollen, die nicht jeder erwähnen darf, brauchen du und der Bot die Berechtigung *@everyone, @here und alle Rollen erwähnen*.
- Sind mehrere Einträge neu, benachrichtigt jeder davon die Rollen.
- **Neuesten Eintrag als Test senden** zeigt die Erwähnungen, benachrichtigt aber niemanden.

## YouTube-Kanäle

YouTube bietet für jeden Kanal einen Feed an: `https://www.youtube.com/feeds/videos.xml?channel_id=UC…`

Die ID, die mit `UC` beginnt, findest du auf der Seite des Kanals: Öffne die Beschreibung und klicke auf **Kanal teilen** und dann auf **Kanal-ID kopieren**.

## So funktioniert es

- Jeder Feed wird etwa alle {{rss_poll_interval_minutes}} Minuten geprüft.
- Gibt es viele neue Einträge auf einmal, erscheinen sie in kleinen Gruppen, der älteste zuerst.
- Einträge, die erscheinen, während ein Feed pausiert oder das Modul ausgeschaltet ist, werden nicht nachgeholt.
- Ein Server kann bis zu {{rss_max_feeds_per_guild}} Feeds haben. Derselbe Feed kann in mehreren Kanälen erscheinen.

## Wenn etwas nicht funktioniert

Die Liste zeigt den letzten Fehler jedes Feeds.

- **Der Feed kann nicht gelesen werden:** Der Bot versucht es weiter, mit immer längeren Pausen von bis zu einem Tag.
- **Der Bot kann im Kanal nicht schreiben:** Er versucht es innerhalb einiger Stunden mehrmals. Nach fünf Fehlern wird der Feed pausiert. Korrigiere die Berechtigungen oder wähle einen anderen Kanal und klicke dann auf **Fortsetzen**.
- **Kein Feed:** Du brauchst die Adresse des Feeds selbst, nicht die der Website. Sie endet oft auf `/feed`, `/rss` oder `.xml`.

## Gut zu wissen

- Du kannst nur Kanäle auswählen, in denen du selbst schreiben darfst. Feeds in Kanälen, die du nicht sehen kannst, stehen ohne den Namen des Kanals in der Liste.
- Erwähnungen im Text von Einträgen benachrichtigen niemanden.
- Adressen mit Benutzername und Passwort sind nicht möglich. Alle, die dieses Modul benutzen dürfen, sehen die Adresse eines Feeds. Füge deshalb keine privaten Feeds hinzu, die andere nicht lesen sollen.
