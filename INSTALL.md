# Kurulum

## Windows

Windows 10/11 x64 için AdaletVPN'in 0.3.3 kaynak kodu [windows/](windows/) klasöründedir. Kurulum paketi hazırlandığında [Releases](https://github.com/adalettekno/AdaletVPN/releases) üzerinden edinilebilir. AKİS 64 bit kart sürücüsü ayrıca kurulmuş olmalıdır. VPN bağlantısını kesip uygulamayı kapattıktan sonra Windows Ayarları > Uygulamalar üzerinden kaldırılabilir. Kurulum paketi üretimi: [Windows rehberi](windows/README.md).

## Linux

`adaletvpn_1.1.2_amd64.deb` dosyasını yazılım kurucusuyla açın. Kurucu açmazsa, dosyanın bulunduğu dizinde:

```sh
sudo apt install ./adaletvpn_1.1.2_amd64.deb
```

Kurulum bitince AdaletVPN uygulama menüsünde görünür. Masaüstüne kısayol konmaz.

E-imza çubuğunun sürücüsü bu pakette yok. AKİS kuruluysa uygulama sırayla şu dosyalara bakar:

- `/usr/lib/libakisp11.so`
- `/usr/lib/x86_64-linux-gnu/libakisp11.so`
- `/usr/lib/aarch64-linux-gnu/libakisp11.so`

Sürücü başka bir yerdeyse:

```sh
adaletvpn --vpn --module /tam/yol/surucu.so
```

Paket Debian ve Ubuntu tabanlı sistemler içindir. amd64 paketi 64 bit Intel ve AMD içindir. ARM makinede o paketi kurmayın. Kayıtlı şifre için açık bir Secret Service kasası gerekir; GNOME Anahtarlık ve KWallet bunu karşılar.

# Kaldırma

Önce bağlantıyı kesin ve uygulamayı kapatın.

```sh
sudo apt remove adaletvpn
```

Bu, kasadaki sicil, parola ve PIN kayıtlarını silmez. Onları paket dururken uygulamadaki «Kaydı sil» düğmesiyle kaldırın.

# Derleme

`cc` ve `dpkg-deb` kurulu olsun. Depo kökünde:

```sh
python3 tools/build_deb.py
```

Paket `dist/amd64/AdaletVPN.deb` olarak yazılır. Mimari farklıysa klasörün adı değişir. Derleme komutu paketi kurmaz.
