Mitglieder nehmen über einen Button an einer Verlosung teil. Am Ende zieht der Bot die Gewinner und verkündet sie.

## Eine Verlosung erstellen

Öffne auf der Website deinen Server im Dashboard, wähle **Verlosungen** und klicke auf **Neue Verlosung**. In Discord öffnet `/raffle create` ein Formular mit denselben Feldern. Ohne Angabe eines Kanals erscheint die Verlosung im aktuellen Kanal.

| Feld | Regeln |
|---|---|
| Name | Bis zu 256 Zeichen |
| Beschreibung | Bis zu 4.000 Zeichen. Formatierungen von Discord wie `**fett**` funktionieren |
| Anzahl der Gewinner | 1 bis 50 |
| Ende | Eine Minute bis ein Jahr in der Zukunft, in der Zeitzone des Servers |
| Bild-URL | Optionale Adresse eines Bildes, die mit `https://` beginnt |

In Discord kann das Ende eine Dauer oder ein Datum sein:

- `30m`, `12h`, `3t 12h`, `2w`
- `31.01.2027 20:00` oder `2027-01-31 20:00`

Ein Server kann bis zu {{raffles_max_active_per_guild}} laufende Verlosungen haben.

## Teilnehmen

Alle, die die Nachricht sehen, können auf **Teilnehmen** klicken. Dafür ist keine Berechtigung für den Bot nötig. Jedes Mitglied nimmt höchstens einmal teil. Ein weiterer Klick bietet an, die Teilnahme zurückzuziehen. Die Anzahl der Teilnahmen in der Nachricht wird etwa einmal pro Minute aktualisiert.

Die Seite einer Verlosung auf der Website listet alle Teilnehmer auf. Wer dieses Modul verwenden darf, sieht ihre Namen und den Zeitpunkt der Teilnahme.

## Die Gewinner ziehen

- Die Gewinner werden automatisch innerhalb von etwa zwei Minuten nach dem Ende gezogen. Sobald das Ende erreicht ist, kann niemand mehr teilnehmen.
- Alle Teilnahmen haben dieselbe Chance. Wer den Server verlassen hat, wird übersprungen.
- Die Gewinner werden in einer Antwort auf die Verlosung erwähnt und benachrichtigt. Gibt es weniger Teilnahmen als Gewinner, gewinnen alle.

Verlosungen lassen sich auf der Website oder mit diesen Befehlen verwalten:

- `/raffle end` zieht sofort.
- `/raffle cancel` beendet eine Verlosung ohne Gewinner.
- `/raffle reroll` zieht jemand anderen anstelle eines Gewinners. Bei mehreren Gewinnern wählst du mit `user` aus, wer ersetzt wird. Niemand kann dieselbe Verlosung zweimal gewinnen.

## Gut zu wissen

- Ist das Modul ausgeschaltet, kann niemand teilnehmen und es wird nichts gezogen. Verlosungen, die in dieser Zeit enden, werden gezogen, sobald es wieder eingeschaltet ist.
- Kann der Bot am Ende nicht in den Kanal schreiben, bleiben die Gewinner gespeichert und stehen auf der Website. Er versucht einen Tag lang jede Stunde, sie zu verkünden.
- Verlosungen in Kanälen, die du nicht sehen kannst, werden nicht aufgelistet.
- Beendete Verlosungen werden nach {{raffles_retention_days}} Tagen gelöscht. Danach kann niemand anderes mehr gezogen werden.
