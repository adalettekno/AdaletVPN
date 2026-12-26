# Geliştirme ve doğrulama

Python 3.10+ ve GTK 4 gerekir. Üretim bağımlılıkları `tools/build_deb.py` içinde tanımlıdır. CI, Ubuntu 24.04 sistem Python/GTK paketlerini kullanır; gerçek VPN, e-imza veya parola kasasına erişmez.

Arayüz GTK'nın masaüstü temasından aldığı yazı tipi ve boyutunu kullanır. Özel bir font dosyası paketlenmez veya yüklenmez. Font ailesi sistemde zorunlu tutulmaz; Türkçe karakterler ve farklı ölçekler sistem fontlarıyla sınanır. CI yerleşim kontrolünü sistem varsayılanına ek olarak Noto Sans 10, Cantarell 11 ve DejaVu Sans 12 ile çalıştırır. Bağlantı durumu alanı bütün durum metinleri için önceden yer ayırır; durum değişirken form alanlarının ve bağlantı düğmesinin konumları sabit kalmalıdır.

Sistem GI paketlerini gören bir geliştirme ortamı:

```sh
/usr/bin/python3 -m venv --system-site-packages .venv
.venv/bin/python -m pip install -r requirements-dev.txt 'cryptography>=42'
.venv/bin/python tools/check_quality.py
PYTHONPATH=src .venv/bin/python -m unittest discover -s tests
PYTHONPATH=src .venv/bin/python tools/check_ui.py
PYTHONPATH=src .venv/bin/python tools/check_window_layout.py
```

Son iki komut masaüstünde örnek verili pencereler açar. Başsız CI ortamında `dbus-run-session -- xvfb-run -a` ile çalıştırılır. `check_ui.py` geçici tercih dizini ve sahte kart/VPN/kasa kullanır; durum satırını, doğrudan kayıt silme düğmesini, klavyeyi, bağlantı/iptal yaşam döngüsünü, temaları, yazı ölçeklerini ve bağlıyken kapanışı kontrol eder. `check_window_layout.py` sertifika taramasından önce ve sonra, uzun sertifika adlarında ve sertifika bulunamadığında pencere yerleşiminin sabit kalmasını; ayrıca tepsi düğmesinin ve Hakkında penceresinin davranışını kontrol eder. Yazı ölçeği kontrolleri bütün eski alanların taşmasız olduğunu garanti etmez. Birim testleri Debian paketini de derler, ancak kurmaz.

Ruff kuralları `pyproject.toml` içindedir. Biçim kontrolü yeni ayrılmış bileşenlere uygulanır; liste `tools/check_quality.py` içindedir. Tepsiye küçültme yalnızca kullanıcı isteğiyle yapılır; uçuş animasyonu yoktur.

# Sorumluluklar

- `core.py`: bağlantı durumları, sertifika kontrol kodları, temizlik ve bağlantı izleme sonuçları.
- `preflight.py`: VPN profili ve sertifika uygunluğu, yerel bağımlılıkların kontrolü ve kimlik doğrulama öncesi TCP sunucu erişim testi.
- `connection_view.py`: GTK'dan bağımsız, salt okunur düğme/durum kararları. Kimlik bilgisi içermez.
- `vault_coordinator.py`: kasa görevleri, iptal sırası, geç gelen yanıt koruması ve hatırlama tercihleri. İşlem türü açık `VaultOperation` değeridir.
- `vault.py`: kasa isteklerinin yardımcı sürece güvenli aktarımı, sertifika anahtarlarının ve kayıtların doğrulanması, zaman aşımı ve hata yönetimi.
- `vault_worker.py`: Secret Service üzerinden kalıcı, kilidi açık kasanın denetlenmesi ve libsecret ile kayıt okuma, yazma ve silme işlemleri. Ayrıntılar: [Şifre kasası](password-vault.md).
- `async_bridge.py`: GTK tarafından tetiklenen, genel asyncio API'lerini kullanan sınırlı olay döngüsü adımları.
- `certificate_details.py`: sertifika ayrıntılarının sunumu.
- `ui.py` / `layout.py`: kullanıcı olayları, pencere yaşam döngüsü ve yerleşim. Standart küçültme ile tepsiye küçültme ayrı kullanıcı eylemleridir.

# Tanılama

Canlı bağlantı isteğinde önce `vpn.uyap.gov.tr:443` için DNS çözümlemesini de kapsayan beş saniyelik TCP erişim kontrolü yapılır. Bu aşama PIN, parola veya sertifika göndermez; başarılı olması TLS doğrulamasının ya da UYAP kimlik doğrulama hizmetinin çalıştığının garantisi değildir. Erişim sağlanamazsa sertifika yeniden taranmadan ve kimlik doğrulama yardımcısı başlatılmadan işlem durdurulur. Dahili hata kodu `server_unreachable` olarak belirlenir; kullanıcıya şu açıklama gösterilir: "UYAP VPN sunucusuna erişilemiyor. İnternet bağlantınızı kontrol ediniz. UYAP sistemlerinde geçici kesinti veya bakım çalışması olabilir."

Kimlik doğrulama yardımcısının mevcut 90 saniyelik süresi ve arayüzün bağlantı işlemi için kullandığı 150 saniyelik süre, TCP kontrolünden ayrı tutulur. `asyncio.wait_for` zaman aşımından sonra iptal edilen işlemin tamamlanmasını beklediğinden, çalışan yardımcı süreçlerin kapatılması ve NetworkManager temizliği bu süreleri aşabilir. Temizlik tamamlanmadan yeniden bağlantıya izin verilmemesi güvenlik açısından önemlidir.

Beklenmeyen arayüz, görev ve olay döngüsü hataları Python `adaletvpn` günlükleyicisine yazılır. Yalnızca tanımlı işlem aşaması, sabit hata kodu ve kaynak dosyası/satır konumları kaydedilir. İstisna mesajı, kaynak satırı, yerel değişkenler, sicil, PIN, parola ve oturum çerezi kaydedilmez. Destek için terminalden başlatılan uygulamanın standart hata çıktısı kullanılabilir. Günlükler gerçek VPN doğrulamasının yerine geçmez.
