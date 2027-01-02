# AdaletVPN - Windows 0.3.3

Bu klasör güncel Windows kaynaklarını içerir.
C# / WPF / .NET 10, Windows x64.

## 0.3.3 değişiklikleri

- VPN isteğinde kart tarama zamanlayıcısı durur. Devam eden kart veya hazırlık denetimi yardımcı sürecinin kapanması beklenir; bundan sonra sunucu erişim denetimi ve kimlik doğrulama başlar. İptal edilse bile kart temizliği beklenir.
- VPN bağlıyken pencere açık veya sistem tepsisinde olsa da otomatik tarama, elle yenileme ve hazırlık durumu üzerinden yeniden AKİS kartı okuma yapılmaz. Hazırlık durumu yalnızca yerel dosya ve önceden okunan sertifika bilgilerini gösterir. Kart taraması ancak VPN güvenli biçimde kapandıktan sonra devam eder.
- Kart sağlayıcısının oturumu kapattığı doğrulanamazsa yeni PIN denemesi veya kart okuması başlatılmaz. Bu durum açık bir hata mesajıyla bildirilir. AdaletVPN herhangi bir diğer uygulamanın kart oturumunu zorla kapatmaz.
- Windows Program Ekle/Kaldır listesinde ürün adı yalnızca `AdaletVPN`; sürüm numarası ayrı sürüm alanında `0.3.3` olarak gösterilir.

## 0.3.2 değişiklikleri

- Bağlan düğmesine basıldığında `vpn.uyap.gov.tr:443` için DNS çözümlemesini de kapsayan beş saniyelik TCP erişim kontrolü yapılır. Bu sırada PIN, parola veya sertifika iletilmez; erişim sağlanamazsa kimlik doğrulama yardımcısı başlatılmaz ve kasa kayıtları silinmez. İşlem iptal edilebilir. TCP başarısı TLS veya kimlik doğrulama başarısını garanti etmez.
- Arayüz Windows'un güncel sistem mesaj yazı tipini ve boyutunu kullanır. Durum rozeti iki satır için önceden yer ayırır; bağlantı çemberi ve form alanları durum metni değiştiğinde yer değiştirmez.
- 0.3.1'deki Windows Kimlik Bilgisi Yöneticisi kalıcılığı, AKİS kart okuma, tepsi ve VPN temizleme davranışları korunur. Linux'a özgü Secret Service, GTK ve NetworkManager kodları Windows'a kopyalanmaz.
- Kaynak: GitHub `df689ed`, `791fcb3`, `1d59744`, `727dada`, `ceb5fc3` (27.12.2026, Türkiye saati). Windows uyarlaması 02.01.2027.

## Çalıştırma

Hazırlanan pakette `AdaletVPN.exe` dosyasını açın. Uygulama normal kullanıcı
yetkisiyle çalışır. Başarılı e-imza kimlik doğrulamasının ardından yalnızca
tünel yardımcısı için Windows yönetici izni istenir.
AKİS 64 bit sürücüsünün (`C:\Windows\System32\akisp11.dll`) kurulu ve kartın takılı
olması gerekir. Liste, VPN bağlı değilken doğrudan takılı karttan okunur ve pencere açıkken yenilenir.
Sertifika okuma PIN istemez. Uygulama kart sürücüsü kurmaz.

1. Sertifikanızı seçin. Ayrıntı ve hazırlık durumu bilgi düğmesindedir; listeyi yenilemek için ok düğmesine basın.
2. `ab` ile başlayan sicilinizi, bilgisayar şifrenizi ve e-imza PIN'inizi girin.
3. Sağdaki **Bağlan** düğmesine basın. Uygulama girilen PIN'i doğrudan
   AKİS/PKCS#11 oturumunda kullanır; Windows sertifika sağlayıcısının PIN
   penceresine geri dönüş yapmaz.
4. Bağlantıyı aynı düğmeyle kesin. Küçültme sistem tepsisine gönderir;
    tepsi simgesine tek sol tıklama pencereyi geri getirir. Çıkış bağlantıyı kapatır.

PIN alanındayken Enter bağlantı işlemini başlatır; Escape devam eden bağlantı isteğini iptal eder.
Kart PIN'i veya kurum parolası otomatik tekrar gönderilmez. Kalan PIN hakkı
uyarısında işlem durdurulur. Kartı kilitlememek için kalan hakları kart
sağlayıcısının aracı üzerinden kontrol edin.

## Geliştirme ve paketleme

.NET 10 SDK ve Windows x64 gerekir. SDK `.tools/dotnet` içindeyse derleme betiği
onu bulur; aksi halde PATH'teki `dotnet` kullanılır.

Bu klasörde PowerShell ile:

```powershell
.\tools\Get-OpenConnect.ps1
.\tools\Build-Windows.ps1
```

İlk komut OpenConnect 9.21 GnuTLS x64 bileşenlerini ve imzalı Wintun DLL'ini
indirir; kurucu çalıştırmaz, sürücü kurmaz, bağlantı başlatmaz.
İkinci komut derler, çevrimdışı kontrolleri çalıştırır, .NET çalışma zamanını
içeren bağımsız bir klasör ve ZIP paketi oluşturur:

- `artifacts/AdaletVPN/AdaletVPN.exe`
- `artifacts/AdaletVPN-Windows-x64.zip`

Klasörü tüm içeriğiyle taşıyın; yalnızca `.exe`yi kopyalamayın. `-FrameworkDependent`
seçeneğiyle paketlenirse hedef bilgisayarda .NET 10 Windows Desktop Runtime gerekir.
Windows x64 için ayrıca tek dosyalı Inno Setup kurucusu üretilir. Kurulum paketi
`.NET` çalışma zamanını içerir; AKİS kart sürücüsünü içermez.

## Yapı

- `AdaletVPN.Core`: sertifika okuma, UYAP adres/oturum doğrulama, kimlik doğrulama
  formu kuralları, Windows Credential Manager, sınırlı boyutlu IPC protokolü.
- `AdaletVPN.Desktop`: WPF arayüzü, durum yönetimi, şifre alanları, sistem tepsisi.
- `AdaletVPN.Worker`: ayrı süreçte yerel OpenConnect API çağrıları. Kimlik doğrulama
  kullanıcı yetkisiyle; tünel aynı kullanıcının yükseltilmiş yardımcısıyla yürütülür.
  AKİS DLL'i Pkcs11Interop 5.3.0 üzerinden çağrılır. GnuTLS'in özel URL ve harici
  imzalama API'si, kartın imzalarını OpenConnect'e iletir. Kartın özel anahtarı
  dışarı çıkarılmaz; CNG/CAPI anahtarı açılmaz. RSA PKCS#1 ve EC imzaları desteklenir.
- `AdaletVPN.Checks`: ek test çerçevesi gerektirmeyen konsol kontrol paketi.

Arayüz ile yardımcılar rastgele isimli, yalnızca aynı kullanıcıya açık named pipe
üzerinden konuşur; iki taraf süreç kimliklerini doğrular. Sırlar komut satırına,
ortam değişkenlerine veya uygulama günlüklerine yazılmaz. Yerel kütüphane, uygulama
yanındaki `native/win-x64` klasöründen tam yolla yüklenir.

Tünel yalnızca izinli UYAP alan adlarına açılır ve kimlik doğrulama sırasında elde
edilen sunucu sertifikası özetiyle eşleştirilir. Otomatik tekrar kimlik doğrulama
yoktur. Her oturum kendi `AdaletVPN-<süreç kimliği>` Wintun adaptörünü kullanır.
Arayüz kapanırsa boru kapanışı yardımcıya iptal gönderir. Yardımcı durmazsa arayüz
temizliğin tamamlandığını varsaymaz; yeniden bağlantı başlatılmasını engeller.
Zorla kapatma, süreç çökmesi veya elektrik kesintisi sonrası ağ durumu ayrıca
kontrol edilmelidir; kalıcı kurtarma hizmeti bu sürümde yoktur.

## Bilgileri hatırlama

İki hatırlama seçeneği de varsayılan olarak kapalıdır. Sicil ve bilgisayar şifresi
yalnızca başarılı bağlantıdan sonra Windows Kimlik Bilgisi Yöneticisi'ne kaydedilir.
0.3.1 ve sonraki sürümlerle kaydedilen bilgiler aynı bilgisayarda ve aynı Windows hesabında yeni
oturumda da okunabilir. Eski oturum kaydı kaybolmuşsa bilgileri bir kez girip
**Hatırla** seçiliyken bağlantı kurun.
PIN ancak ayrıca seçilmişse kaydedilir. PIN izni kapatılınca seçili sertifikanın
kayıtlı PIN'i kaldırılır; diğer sertifikalar seçildiklerinde aynı kural uygulanır.
Kesin PIN reddinde kayıtlı PIN, kesin kurum parolası reddinde o sertifikanın kaydı
kaldırılır. Ağ hatası, bağlantı öncesindeki beş saniyelik TCP kontrolünün
başarısız olması dahil, kayıt silmez. **Kayıtlı bilgileri sil**, yalnızca bu Windows
kullanıcısının `AdaletVPN/Windows/` önekli kayıtlarını kaldırır ve sonucu doğrular.

Yerel uygulama verisindeki `AdaletVPN/preferences.json` yalnızca açık/kapalı
tercihlerini tutar. Python/Linux kayıtları otomatik taşınmaz. Yönetilen bellekteki
string içeriklerinin fiziksel olarak sıfırlandığı iddia edilmez.

## Kontroller

`windows` klasöründe:

```powershell
dotnet build AdaletVPN.slnx -c Release
dotnet run --project tests/AdaletVPN.Checks -c Release --no-build
dotnet run --project tests/AdaletVPN.Checks -c Release --no-build -- --integration --vault
```

Son komut gerçek yerel DLL'i ayrı süreçte yükler, named pipe iletişimini sınar,
Windows kasasında rastgele anahtarlı örnek bir kayıt oluşturup siler. Gerçek
kullanıcı kaydını silmez; VPN'e bağlanmaz ve gerçek PIN kullanmaz.

Yönetici yetkili yardımcıyı da ağa bağlanmadan sınamak için son komuta
`--elevated` eklenebilir. Bu seçenek Windows UAC izni isteyebilir. 0.3.3 test sonuçları [doğrulama kaydındadır](BUILD-REPORT.md).

`--certificate`, kurulu sertifikanın yalnızca herkese açık kısmını GnuTLS'e
yükler; özel anahtarı açmaz, PIN kullanmaz ve ağa bağlanmaz. En az bir geçerli
Windows kişisel sertifikası gerektirir.

`--akis`, aynı sertifikayı karttan doğrudan PKCS#11 ile okur ve GnuTLS adaptörüne
yükler. Kartta oturum açmaz, PIN göndermez ve gerçek kartla imza üretmez.
`--integration` kapsamındaki RSA/EC imza kontrolü yalnızca geçici yazılımsal
anahtarlarla yapılır. Desteklenmeyen RSA-PSS yetenek sorgusu PIN denemesi sayılmaz
ve daha sonraki desteklenen imzaları engellemez.

PIN ile `C_Login` yalnızca bir kez çağrılır. Düşük/son deneme hakkı, kilitli PIN,
PIN değiştirme zorunluluğu veya kartın kendi güvenli PIN aygıtını gerektirmesi
durumunda PIN gönderilmeden durulur. Her imza için ayrı doğrulama isteyen kartlar
bu tek oturumlu akışta desteklenmez. Windows PIN penceresine sessiz geri dönüş yoktur.

0.1.1 sürümü, OpenConnect sertifika adresinde sertifikanın parmak izi yerine
Windows anahtar kimliğini kullanır. Bu iki kimlik farklı olabilir. Parmak izi
sertifika seçimi ve kasa kaydı için korunur; yüklenen herkese açık sertifika
seçilen sertifikayla ayrıca karşılaştırılır. Hazırlık durumu bu okumayı da sınar.
Sürümün ayrı klasöre paketlenmesi için:

```powershell
.\tools\Build-Windows.ps1 -OutputName AdaletVPN-0.3.3 -SkipArchive
.\tools\Build-Installer.ps1
```

Gerçek kartla UYAP doğrulaması, tünel/DNS/yönlendirme kurulması ve kaldırılması,
kart çıkarma, uyku/uyanma ve bağlantı kaybı senaryoları cihaz üzerinde ayrıca
doğrulanmalıdır. Kullanıcı 0.1.1 ile VPN bağlantısının kurulduğunu ve Windows
sağlayıcısının ayrı PIN penceresi açtığını bildirdi. 0.2.0'ın doğrudan AKİS
PIN/imzalama akışının gerçek UYAP denemesi kullanıcı tarafından yapılmalıdır.

Inno Setup 6 gereklidir. Kurulum dosyası "artifacts/AdaletVPN-0.3.3-Kurulum.exe" olarak üretilir; "-Compiler" ile ISCC.exe yolu belirtilebilir.

## Üçüncü taraf lisansları

Lisans metinleri ve kaynak erişim bilgileri [third-party/NOTICE.md](third-party/NOTICE.md) dosyasındadır. Kurucu bunları uygulama dizinindeki `third-party` klasörüne ekler. [Kaynak eşleştirme kaydı](third-party/SOURCE-PROVENANCE.md) doğrulanan ve henüz doğrulanmayan paketleri ayrı gösterir.
