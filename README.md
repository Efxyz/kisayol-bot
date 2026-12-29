# Kısayol Bot

Klavyeden veya mouseden seçtiğiniz bir tuşa (veya tuş kombinasyonuna) bastığınızda, önceden belirlediğiniz linki/metni otomatik olarak yapıştıran ve isteğe bağlı olarak **Enter** tuşuna basan Windows arka plan botu.

## Özellikler

- **Çoklu Kısayol Paneli:** İstediğiniz kadar kısayol ekleyebilir, düzenleyebilir, silebilir veya tek tek aktif/pasif yapabilirsiniz.
- **Klavye & Mouse Desteği:**
  - Klavye tuşları (`F1–F24`, harfler, rakamlar, `Numpad`, yön tuşları, vb.) ve kombinasyonlar (`Ctrl + ...`, `Alt + ...`, `Shift + ...`).
  - Mouse orta tuşu (`Orta Tık`), yan tuşlar (`Mouse 4 (Geri)`, `Mouse 5 (İleri)`) veya modifier ile tıklamalar (`Ctrl + Sağ Tık`, vb.).
  - Güvenlik için yalın Sol Tık / Sağ Tık tek başına atanamaz.
- **Enter Kontrol Kutucuğu:** Her kısayol için **"Yapıştırdıktan sonra Enter'a bas"** kutucuğu ile sadece yapıştırma veya yapıştırıp Enter'a basma arasında seçim yapabilirsiniz.
- **Rastgelelik Modu (İnsan Hızında Yazım):**
  - Birden fazla cümle girip (her satıra 1 cümle) her tetiklemede birini rastgele seçtirebilirsiniz.
  - **10 Yazı Bekleme Kuralı:** Seçilen bir cümle, belirlediğiniz bekleme sayısı (varsayılan `10`) kadar farklı yazı geçmeden tekrar seçilmez; 11. yazıda diğer uygun cümlelerle birlikte tekrar **rastgele seçilme şansı** kazanır.
  - **İnsan Hızında & Türkçe Q Klavye Hatalı Yazım:** Metin panoya kopyalanmak yerine karakter karakter insan hızında (doğal vuruş aralıkları ve kısa duraksamalarla) yazılır. İsteğe bağlı olarak gerçek **Türkçe Q klavyede** yakın komşu tuş hataları yapar; ufak yanlışlıkları hızla düzeltir, çok yanlış yazdığında kelimenin o kısmını `Backspace` ile silip baştan temizce yazar.
  - **Acil İptal:** Yazım sürerken `ESC` tuşuna basarak veya botu duraklatarak aktif yazımı anında iptal edebilirsiniz.
  - URL'lerde (`http://`, `https://`, `www.`) kalıcı yazım hatası bırakılmaz.
- **Önceki Panoyu Koruma:** Yapıştırma sonrasında önceki pano metniniz otomatik olarak geri yüklenir (panelden açılıp kapatılabilir).
- **Arka Planda Çalışma (Sistem Tepsisi):** Panel kapatıldığında bot kapanmaz; sağ alt sistem tepsisinde çalışmaya devam eder. Tepsi menüsünden `Paneli Aç`, `Duraklat / Devam Et`, `Başlangıçta Otomatik Başlat` ve `Çıkış` seçeneklerine ulaşabilirsiniz.
- **Bilgisayar Açıldığında Otomatik Başlatma:** İlk açılışta Windows başlangıcına (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`) `--minimized` parametresi ile eklenir; paneldeki kutucuktan veya tepsiden dilediğiniz zaman açıp kapatabilirsiniz.

## Kullanım

1. `dist\KisayolBot.exe` dosyasını çalıştırın (kurulum gerektirmez, .NET 9 Windows Desktop Runtime kurulu Windows sistemlerde doğrudan çalışır).
2. Sağ taraftaki **Yeni Kısayol Ekle** panelinde **Tuş Yakala** butonuna tıklayın ve klavyeden veya mouseden istediğiniz tuşa basın (iptal için `ESC`).
3. **Yapıştırılacak Link veya Metin** alanına linkinizi/metninizi yazın.
4. Linki yapıştırdıktan sonra otomatik `Enter` basılmasını istiyorsanız **"Yapıştırdıktan sonra Enter'a bas"** kutucuğunu işaretli bırakın; yalnızca yapıştırmasını istiyorsanız işaretini kaldırın.
5. **Kısayol Ekle** butonuna tıklayın.
6. Paneli kapattığınızda veya **Arka Plana Gizle** dediğinizde bot sistem tepsisinde aktif kalır.

> **Not:** Ayarlarınız `%AppData%\KisayolBot\config.json` konumunda, hata günlükleri `%AppData%\KisayolBot\bot.log` konumunda saklanır.

## Geliştirme, Test ve Derleme

```powershell
# Birim testlerini çalıştır
dotnet run --project tests\KisayolBot.Tests\KisayolBot.Tests.csproj

# Tek dosya çalıştırılabilir sürümü üret (dist\KisayolBot.exe)
dotnet publish src\KisayolBot\KisayolBot.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o dist

# Üretilen .exe dosyasının duman testini (hook + pencere + tepsi) çalıştır
.\dist\KisayolBot.exe --smoke-test | Out-Host
```
