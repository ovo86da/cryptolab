// Página de ataque de la demostración (T19): CSRF, clickjacking y passkey pedida desde
// otro origin. Sirve las páginas de wwwroot en https://localhost:7199 (mismo sitio que el
// banco, otro origen) y en http://127.0.0.1:7198 (otro sitio), y hace de servidor del
// phishing en la página de passkey (PasskeyRelay). El arranque está en AttackPageHost.
using CryptoLab.AttackPage;

AttackPageHost.Create(args).Run();
