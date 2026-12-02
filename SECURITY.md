# Security / Sicurezza

*English first, italiano sotto.*

## Reporting a vulnerability

Please **do not open a public issue** for a security problem. Use GitHub's private
reporting instead: on the repository page, **Security → Report a vulnerability**.
You will get an answer there. This is a spare-time project maintained by one
person, so allow some days.

Only the latest released version is supported: fixes are not back-ported.

## What is in scope

A problem in this program, for example:

- the recorder password being written to disk or to a log file in clear text
  (it is stored encrypted for the current Windows user with DPAPI, and logs mask
  credentials in URLs);
- the program contacting a host other than the devices you configured (it is
  meant to talk only to those, on the local network, and to no Internet service);
- a crafted response from a device or a crafted file making the program crash,
  hang or run code.

## What is not in scope

- **The devices themselves.** Recorders and cameras authenticate RTSP with Basic
  authentication, so credentials cross the network unencrypted; their firmware is
  old and unmaintained. These are limits of the hardware, described in the README:
  keep the devices on a network you trust and do not expose them to the Internet.
  Vulnerabilities in the firmware belong to the manufacturer.
- Anything that requires an attacker who already controls your Windows account.

## When you report or ask for help

Never post passwords, serial numbers, MAC addresses, public IP addresses or
network captures that contain them, neither in a report nor in a normal issue.

---

## Segnalare una vulnerabilità

Per un problema di sicurezza **non aprire una segnalazione pubblica**. Usa la
segnalazione privata di GitHub: nella pagina del repository, **Security → Report
a vulnerability**. La risposta arriva lì. È un progetto portato avanti nel tempo
libero da una persona sola: metti in conto qualche giorno.

È supportata solo l'ultima versione pubblicata.

## Cosa riguarda

Un difetto di questo programma, per esempio: la password del registratore scritta
in chiaro su disco o in un file di log (è salvata cifrata per l'utente Windows
corrente, e nei log le credenziali negli indirizzi sono mascherate); il programma
che contatta un indirizzo diverso dai dispositivi configurati; una risposta di un
dispositivo o un file costruiti apposta che lo fanno bloccare o gli fanno
eseguire codice.

## Cosa non riguarda

- **I dispositivi.** Registratori e telecamere autenticano il video con il metodo
  Basic, quindi le credenziali viaggiano in chiaro sulla rete, e il loro firmware è
  vecchio e non più aggiornato. Sono limiti dell'hardware, descritti nel README:
  vanno tenuti su una rete di cui ti fidi e non esposti a Internet. Le
  vulnerabilità del firmware riguardano il produttore.
- Ciò che richiede un attaccante che controlla già il tuo account Windows.

## Quando segnali o chiedi aiuto

Non pubblicare mai password, numeri di serie, indirizzi MAC, indirizzi IP pubblici
o catture di rete che li contengono, né in una segnalazione di sicurezza né in una
normale.
