# Datenschutzerklärung

> Vorlage. Sie beschreibt, was die Software standardmäßig tut. Ersetze alles in eckigen Klammern, entferne Unzutreffendes und lass den Text prüfen.

## Verantwortlich

[Name, Anschrift und E-Mail-Adresse]

## Welche Daten verarbeitet werden

| Daten | Zweck | Löschung |
|---|---|---|
| Anmeldung: Discord-Benutzer-ID, Name, Adresse des Profilbilds, verschlüsselte Discord-Zugriffstoken | Benutzung des Dashboards | Nach {{session_days}} Tagen ohne Benutzung oder beim Abmelden |
| Deine Discord-Server sowie dein Name, deine Rollen und deine Berechtigungen dort | Anzeige der Server, die du verwalten kannst, und Prüfung, was du darfst | Etwa eine Minute im Arbeitsspeicher, keine Speicherung |
| Protokoll: Benutzer-ID, Name, Aktion, betroffener Kanal und Einzelheiten sowie Zeitpunkt von Änderungen | Nachvollziehbarkeit für Server-Administratoren | Nach {{audit_log_retention_days}} Tagen |
| Verlosungen: Inhalt, Benutzer-ID der Person, die sie erstellt hat, Benutzer-IDs und Anzeigenamen der Teilnehmer und Gewinner sowie die Zeitpunkte von Teilnahme und Ziehung | Durchführung der Verlosung | {{raffles_retention_days}} Tage nach dem Ende. Bis zum Ende kannst du deine Teilnahme selbst zurückziehen |
| Ankündigungen: Inhalt, Benutzer-ID und Name des Verfassers sowie Zeitpunkt | Verlauf für Server-Administratoren und berechtigte Rollen | Nach {{announcements_retention_days}} Tagen |
| Texte, die du in ein Formular des Bots in Discord eingibst | Erneutes Öffnen des Formulars nach einem Fehler | Höchstens zwei Stunden im Arbeitsspeicher |
| Einstellungen eines Servers: Name und Symbol, Sprache, Zeitzone, Module, Berechtigungen, Feeds und Streamer sowie die Benutzer-IDs der Personen, die sie hinzugefügt oder geändert haben | Funktionen des Bots | Wenn sie entfernt werden oder zusammen mit dem Server (siehe unten) |
| Einträge der Feeds: Titel, Zusammenfassung, Link, Bildadresse und Name des Autors, wie im Feed veröffentlicht | Veröffentlichung neuer Einträge in Discord | Etwa 90 Tage, nachdem sie aus dem Feed verschwunden sind, oder wenn kein Server den Feed mehr verwendet |
| Beobachtete Twitch-Streamer: öffentliche ID, Name, Adresse des Profilbilds und die Zeiten des letzten Streams | Benachrichtigungen über Streams | Wenn kein Server den Streamer mehr beobachtet |

Wird der Bot von einem Server entfernt, werden alle Daten dieses Servers nach {{left_guild_retention_days}} Tagen gelöscht, oder sofort, wenn ein Administrator das auswählt. Abgelaufene Daten werden einmal täglich gelöscht.

Nachrichten, die der Bot in Discord veröffentlicht hat, sind bei Discord gespeichert und bleiben dort, zum Beispiel Ankündigungen und die Namen von Gewinnern. Die Administratoren des Servers können sie löschen.

Der Bot liest keine Nachrichten auf deinem Server. Er erhält nur die Befehle, Formulare und Schaltflächen, die du benutzt.

## Wer die Daten sehen kann

- **Alle, die den Kanal in Discord sehen können:** was der Bot dort veröffentlicht, zum Beispiel der Verfasser einer Ankündigung und die Gewinner einer Verlosung.
- **Administratoren eines Servers und von ihnen berechtigte Rollen:** die Daten der Funktionen, die sie benutzen dürfen, zum Beispiel die Teilnehmer einer Verlosung.
- **Nur Administratoren eines Servers:** das Protokoll.
- **Der Betreiber dieses Bots:** alle gespeicherten Daten.

[Rechtsgrundlage, zum Beispiel Art. 6 Abs. 1 lit. b und f DSGVO]

## Cookies

Es werden nur Cookies verwendet, die für Funktionen dieser Website nötig sind. Es gibt keine Analyse und keine Werbung.

| Cookie | Zweck | Dauer |
|---|---|---|
| `session` | Anmeldung | {{session_days}} Tage, verlängert sich bei jeder Benutzung |
| `.AspNetCore.Correlation...` | Schützt die Anmeldung vor gefälschten Anfragen | Bis du angemeldet bist, höchstens 15 Minuten |
| `.AspNetCore.Antiforgery...` | Schützt Formulare vor gefälschten Anfragen | Bis der Browser geschlossen wird |
| `.AspNetCore.Culture` | Gewählte Sprache | Ein Jahr |
| `theme` | Gewählter Farbmodus | Ein Jahr |

## Andere Dienste

- **Discord:** Die Anmeldung und alle Funktionen des Bots nutzen Discord. Beim Besuch dieser Website lädt dein Browser außerdem Profilbilder und Serversymbole von Discord. Dabei wird deine IP-Adresse an Discord übertragen. Siehe die [Datenschutzerklärung von Discord](https://discord.com/privacy). [Angaben zur Übermittlung in Länder außerhalb der EU ergänzen, falls erforderlich]
- **Bilder:** Vorschauen im Dashboard laden Bilder direkt von den Adressen, die Benutzer eingegeben haben. Die Betreiber dieser Server erhalten dabei deine IP-Adresse.
- **Twitch:** Der Bot fragt bei Twitch ab, ob die auf den Servern eingetragenen Streamer live sind. Dabei werden keine Daten von Besuchern oder Discord-Benutzern übertragen. [Entfernen, falls nicht verwendet]
- **Feeds:** Der Bot lädt die auf den Servern eingetragenen Feeds. Dabei werden keine Daten von Besuchern oder Discord-Benutzern übertragen.

## Hosting

Die Software selbst speichert keine IP-Adressen.

[Name und Anschrift des Hosting-Anbieters. Welche Daten verarbeitet er, zum Beispiel IP-Adressen in Server-Logs, und wie lange? Gibt es Backups, und wann werden sie gelöscht?]

## Deine Rechte

Du kannst Auskunft über deine Daten, ihre Berichtigung oder ihre Löschung verlangen. Kontakt: [E-Mail-Adresse]

[Weitere Pflichtangaben, zum Beispiel das Beschwerderecht bei einer Aufsichtsbehörde]
