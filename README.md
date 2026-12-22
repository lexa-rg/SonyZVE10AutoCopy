# Sony ZV-E10 AutoCopy

Modern, lightweight, open-source Windows 10/11 desktop utility for automatically detecting Sony memory cards and transferring **RAW/JPG/HEIF photos**, **MP4 videos**, and **XML metadata** with a Fluent UI and one-click non-admin installer.

*(Srpski opis ispod / Serbian documentation below)*

![Sony ZV-E10 AutoCopy UI](docs/ui-screenshot.png)

> [!NOTE]
> **Windows SmartScreen Notice / Napomena za Windows SmartScreen**
>
> **EN:** Because this is a free, open-source project without a commercial code-signing certificate, Windows SmartScreen may show *"Windows protected your PC"* when running `SonyZVE10AutoCopy_Setup.exe`. Click **More info → Run anyway** to proceed. Every official release installer and `SHA256SUMS.txt` is built automatically and transparently from this public source code via [GitHub Actions](.github/workflows/release.yml).
>
> **SR:** Pošto je ovo besplatan open-source projekat bez komercijalnog sertifikata za potpisivanje koda, Windows SmartScreen može prikazati upozorenje *"Windows protected your PC"* pri pokretanju `SonyZVE10AutoCopy_Setup.exe`. Klikni **More info → Run anyway** (Više informacija → Ipak pokreni). Svaki zvanični instaler i `SHA256SUMS.txt` prave se automatski i transparentno iz ovog javnog koda putem [GitHub Actions](.github/workflows/release.yml) procesa.

---

## English

### Features
- **Automatic Sony Card Detection:** Uses Windows WMI (`Win32_VolumeChangeEvent`) to detect Sony SD cards and cameras connected in USB Mass Storage mode, opening the transfer window automatically.
- **System Tray Background Mode:** Runs quietly in the System Tray with quick actions (Open window, Pause auto-detection, Compatible cameras, Language SR/EN, Exit). Closing the window minimizes it back to the tray.
- **Fluent UI (Auto Light / Dark):** Built with C# / .NET 8 WPF and `WPF-UI`, automatically matching your Windows Light or Dark theme in real time.
- **Independent Photo (`DCIM`) & Video (`CLIP`) Controls:**
  - **Photo:** Toggle RAW (`.ARW`), JPG/HEIF (`.JPG`, `.JPEG`, `.HIF`), date folders (`YYYYMMDD` from EXIF `DateTimeOriginal` or file date), and overwrite existing files. Never creates empty folders.
  - **Video:** Toggle Video (`.MP4` / non-XML clips) and XML metadata (`.XML`) from `PRIVATE\M4ROOT\CLIP`, with separate date folder and overwrite toggles.
- **Safe Delete from SD Card (SHA-256 Verified):**
  - Optional **Delete from SD after copy** toggle with a collapsible **Options** panel and an **About Delete** info dialog.
  - Copies atomically via `.part` (`WriteThrough`), reads back from destination bypassing Windows cache (`FILE_FLAG_NO_BUFFERING`), and deletes card files **only** when SHA-256 matches 100%.
  - Extra options: delete SD files already on target (only when SHA-256 matches, never on filename collisions), clean orphan `.XML` / `THMBNL` / `SUB` proxy files, skip camera-protected (`Protect` / `Read-Only`) files, and auto-backup ZV-E10 Mark 1 M1–M4 settings before deleting.
  - Updates `PRIVATE\M4ROOT\MEDIAPRO.XML` (preserving fixed file size padding and keeping a backup) while leaving binary `AVF_INFO` untouched for safety across all Sony models (camera `Recover Image DB` / `Format` reminder shown in report).
- **M1–M4 Settings Backup & Restore (Sony ZV-E10 Mark 1 Only):**
  - Dedicated manager for `PRIVATE\SONY\SETTING\<MODEL>\CAMPRO01.DAT`–`CAMPRO04.DAT` (which ZV-E10 Mark 1 stores only on the SD card and loses on in-camera format).
  - Timestamped local backups stored with app data (`%APPDATA%\SonyZVE10AutoCopy\backups\settings`), optional comments, duplicate skipping, full or per-slot (`M1`–`M4`) verified restore with pre-backup protection, and a built-in **CAMPRO Byte Diff & Hex Inspector**.
- **Non-Blocking Async Transfer & Inline Report:** Smooth progress bar with cancellation support and a clean inline report panel (no annoying completion pop-up dialogs).
- **Safe Eject & Quick Folder Access:** Safely eject the card via Windows API/Shell or jump directly to the destination folder in Explorer.
- **Bilingual Live UI:** Instant `SR | EN` switching without restarting; all preferences persist in `%APPDATA%\SonyZVE10AutoCopy\settings.json`.
- **No Admin Rights Required:** Installs cleanly per-user into `%LOCALAPPDATA%\SonyZVE10AutoCopy` via `SonyZVE10AutoCopy_Setup.exe`.

### Compatible Sony Cameras

| Series | Models |
| :--- | :--- |
| **ZV Series** | ZV-E10, ZV-E10 II, ZV-1, ZV-1 II, ZV-1F, ZV-E1 |
| **Alpha APS-C** | a6100, a6400, a6500, a6600, a6700 |
| **Alpha Full-Frame** | a7 III, a7 IV, a7C, a7C II, a7CR, a7S III, a7R IV, a7R V, a9 II, a9 III, a1 |
| **Cinema Line** | FX30, FX3 |

> **USB Mass Storage Setup:**
> - **SD Card Reader:** Works automatically without any configuration.
> - **Direct USB Cable:** On your Sony camera, go to **Setup → USB → USB Connection** and select **Mass Storage** (on newer cameras, select **Mass Storage (MSC)** when prompted upon connecting USB).

### Installation (Releases)
1. Open the **Releases** page on GitHub and download one of the installers:
   - `SonyZVE10AutoCopy_Setup.exe` — includes the .NET runtime, nothing else to install *(recommended)*.
   - `SonyZVE10AutoCopy_Setup_NoRuntime.exe` — much smaller, but requires the [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0).
2. *(Optional)* Verify integrity against `SHA256SUMS.txt`.
3. Run the installer — no administrator privileges are required.
4. Choose your preferred language (**English** or **Srpski**); it is automatically saved as the app's default language.

### Build from Source

Prerequisites:
- Windows 10 (1903+) or Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (optional, for building `Setup.exe`)

```powershell
# 1. Publish self-contained x64 build
dotnet publish src\SonyZVE10AutoCopy\SonyZVE10AutoCopy.csproj `
  -c Release -r win-x64 --self-contained true -o dist\publish

# 2. Build the Inno Setup installer
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\setup.iss
```

The installer is generated at `dist\installer\SonyZVE10AutoCopy_Setup.exe`.

---

## Srpski

### Mogućnosti
- **Automatska detekcija Sony kartica:** Koristi Windows WMI (`Win32_VolumeChangeEvent`) za prepoznavanje Sony SD kartica i kamera povezanih USB kablom u Mass Storage režimu, uz automatsko otvaranje prozora za kopiranje.
- **Rad u pozadini (System Tray):** Aplikacija radi neprimetno u System Tray-u sa brzim menijem (Otvori prozor, Pauziraj automatsku detekciju, Kompatibilne kamere, Jezik SR/EN, Izlaz). Zatvaranjem prozora aplikacija se samo sakriva u Tray.
- **Fluent UI (automatska Light / Dark tema):** Razvijena u C# / .NET 8 WPF sa `WPF-UI` bibliotekom — automatski prati Windows svetlu i tamnu temu u realnom vremenu.
- **Odvojene kontrole za Foto (`DCIM`) i Video (`CLIP`):**
  - **Foto:** RAW (`.ARW`), JPG/HEIF (`.JPG`, `.JPEG`, `.HIF`), organizacija foldera po datumu (`YYYYMMDD` iz EXIF datuma ili datuma fajla) i opcija prepisivanja postojećih fajlova. Nikada ne kreira prazne foldere.
  - **Video:** Video klipovi (`.MP4` / svi ne-XML fajlovi) i XML metapodaci (`.XML`) iz `PRIVATE\M4ROOT\CLIP`, sa sopstvenim opcijama za foldere po datumu i prepisivanje.
- **Bezbedno brisanje sa SD kartice (SHA-256 verifikacija):**
  - Opcioni prekidač **Obriši sa SD kartice nakon kopiranja** sa padajućim panelom **Opcije** i informativnim prozorom **O brisanju**.
  - Svaki fajl se kopira atomički kroz `.part` (`WriteThrough`), ponovo čita sa cilja van Windows keša (`FILE_FLAG_NO_BUFFERING`) i briše sa kartice **isključivo** ako se SHA-256 100% poklapa.
  - Dodatne opcije: brisanje fajlova koji već postoje na cilju (samo uz SHA-256 potvrdu, nikad kod kolizije imena), brisanje pratećih i siročad `.XML` / `THMBNL` / `SUB` proxy fajlova, preskakanje zaštićenih (`Protect` / `Read-Only`) fajlova i automatski bekap M1–M4 podešavanja pre brisanja.
  - Ažurira `PRIVATE\M4ROOT\MEDIAPRO.XML` (uz očuvanje fiksne veličine i bekap) i ne dira binarni `AVF_INFO` radi potpune bezbednosti svih Sony modela (uz podsetnik za `Recover Image DB` / `Format` u izveštaju).
- **Backup i Restore M1–M4 podešavanja (samo za Sony ZV-E10 Mark 1):**
  - Poseban modul za `PRIVATE\SONY\SETTING\<MODEL>\CAMPRO01.DAT`–`CAMPRO04.DAT` (koje ZV-E10 Mark 1 čuva isključivo na SD kartici i briše pri formatiranju kartice).
  - Čuvanje bekapa po datumu u lokalnoj biblioteci aplikacije (`%APPDATA%\SonyZVE10AutoCopy\backups\settings`), opcioni komentar, izbegavanje identičnih duplikata, vraćanje svih ili izabranih slotova (`M1`–`M4`) uz SHA-256 proveru i pre-bekap, kao i ugrađeni **CAMPRO Byte Diff i Hex pregled**.
- **Asinhrono kopiranje i ugrađeni izveštaj:** Progress bar sa trenutnim fajlom, mogućnost otkazivanja i pregledan izveštaj u samom prozoru bez dosadnih završnih pop-up dijaloga.
- **Bezbedno izbacivanje i otvaranje foldera:** Dugme `Izbaci (Eject)` bezbedno odjavljuje karticu, a `Otvori folder` odmah otvara ciljni direktorijum.
- **Dvojezični interfejs uživo:** Prebacivanje `SR | EN` bez restarta aplikacije; sva podešavanja se čuvaju u `%APPDATA%\SonyZVE10AutoCopy\settings.json`.
- **Instalacija bez administratorskih prava:** Instalira se po korisniku u `%LOCALAPPDATA%\SonyZVE10AutoCopy` putem `SonyZVE10AutoCopy_Setup.exe`.

### Kompatibilne Sony kamere

| Serija | Modeli |
| :--- | :--- |
| **ZV serija** | ZV-E10, ZV-E10 II, ZV-1, ZV-1 II, ZV-1F, ZV-E1 |
| **Alpha APS-C** | a6100, a6400, a6500, a6600, a6700 |
| **Alpha Full-Frame** | a7 III, a7 IV, a7C, a7C II, a7CR, a7S III, a7R IV, a7R V, a9 II, a9 III, a1 |
| **Cinema Line** | FX30, FX3 |

> **Podešavanje za USB Mass Storage režim:**
> - **SD čitač kartica:** Radi odmah bez ikakvih dodatnih podešavanja.
> - **Direktan USB kabl:** Na Sony kameri otvorite **Setup → USB → USB Connection** i izaberite **Mass Storage** (kod novijih modela izaberite **Mass Storage (MSC)** kada povežete USB kabl).

### Preuzimanje i instalacija (Releases)
1. Na GitHub stranici **Releases** preuzmite jedan od instalera:
   - `SonyZVE10AutoCopy_Setup.exe` — sadrži .NET runtime, nije potrebno ništa dodatno *(preporučeno)*.
   - `SonyZVE10AutoCopy_Setup_NoRuntime.exe` — znatno manji, ali zahteva [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0).
2. *(Opciono)* Proverite SHA-256 potpis u fajlu `SHA256SUMS.txt`.
3. Pokrenite instaler — administratorska prava nisu potrebna.
4. Izaberite jezik (**Srpski** ili **English**) — izabrani jezik će automatski biti postavljen i u aplikaciji.

### Samostalni build iz izvornog koda

Potrebni alati:
- Windows 10 (1903+) ili Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (opciono, za pakovanje `Setup.exe`)

```powershell
# 1. Kompajliranje i publish (x64 self-contained)
dotnet publish src\SonyZVE10AutoCopy\SonyZVE10AutoCopy.csproj `
  -c Release -r win-x64 --self-contained true -o dist\publish

# 2. Pakovanje Inno Setup instalera
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" installer\setup.iss
```

Instalacioni paket biće kreiran u `dist\installer\SonyZVE10AutoCopy_Setup.exe`.

---

## License

Licensed under the [MIT License](LICENSE).
