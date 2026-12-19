# Dipendenze di terze parti

Inventario delle licenze delle dipendenze, da aggiornare a ogni nuova dipendenza. Compatibilità con la licenza AGPL-3.0 da verificare prima dell'aggiunta.

| Componente | Versione | Licenza | Verificata |
|---|---|---|---|
| .NET / ASP.NET Core | 10 | MIT | sì |
| Microsoft.EntityFrameworkCore, .Sqlite, .Design | 10.0.15 | MIT | sì |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | sì |
| Microsoft.Extensions.Hosting.Systemd, .WindowsServices (e System.ServiceProcess.ServiceController, Microsoft.Extensions.Logging.EventLog) | 10.0.15 | MIT | sì |
| Microsoft.AspNetCore.Authentication.OpenIdConnect (e Microsoft.IdentityModel.*, System.IdentityModel.Tokens.Jwt) | 10.0.15 | MIT | sì |
| Microsoft.AspNetCore.App.Internal.Assets (script Blazor) | 10.0.14 | MIT | sì |
| PDFsharp | 6.5.0 | AGPL-3.0-only (doppia licenza con una commerciale; dalla 6.5 non più MIT) | sì: PrintServer è AGPL-3.0 e dichiara la licenza con `PdfSharpLicense.SetAgplLicense()` |
| empira.License (dipendenza di PDFsharp dalla 6.5.1) | 7.0.0 | solo avviso di copyright (empira Software GmbH), nessuna condizione d'uso; contiene `PdfSharp.License.dll`, che gestisce la scelta della licenza di PDFsharp | sì: i termini ufficiali (docs.pdfsharp.net/General/License/License.html, letti il 2026-12-19) dicono che PDFsharp 6.5.0 e successive sono in doppia licenza AGPL e commerciale; la licenza adottata resta l'AGPL-3.0 dichiarata con `PdfSharpLicense.SetAgplLicense()`; nel controllo delle licenze NuGet (`01 - PR Quality Gate`) è dichiarato con `license-overrides.json` come `empira-copyright-notice-only`, valido solo per la versione 7.0.0: una versione diversa rifà fallire il controllo e va riesaminata, perché la sua licenza è un file e non un identificativo SPDX |
| System.Security.Cryptography.Pkcs | 10.0.15 | MIT | sì |
| LibreOffice (programma esterno, non distribuito) | - | MPL-2.0 | sì |
| SQLitePCLRaw (core, provider, lib, bundle) | 2.1.13 | Apache-2.0 | sì |
| SQLite (libreria nativa inclusa in SQLitePCLRaw) | - | dominio pubblico | sì |
