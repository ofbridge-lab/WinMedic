<p align="center">
  <img src="src/OfbridgeLab.WinMedic.App/WinMedic.png" width="96" alt="Logo WinMedic">
</p>

<h1 align="center">WinMedic</h1>

<p align="center">
  <b>La réparation automatique de Windows en 1 clic — pensée pour le dépannage PC.</b><br>
  Lance CHKDSK, DISM et SFC dans le bon ordre, puis t'explique le résultat étape par étape.
</p>

<p align="center">
  <a href="https://github.com/ofbridge-lab/WinMedic/releases/latest"><img src="https://img.shields.io/github/v/release/ofbridge-lab/WinMedic?style=flat-square&labelColor=0B0C14&color=00D4FF&label=version" alt="Dernière version"></a>
  <a href="#️-prérequis"><img src="https://img.shields.io/badge/platform-Windows-0B0C14?style=flat-square&labelColor=0B0C14&color=00D4FF" alt="Plateforme Windows"></a>
  <a href="#️-prérequis"><img src="https://img.shields.io/badge/.NET_Framework-4.8-0B0C14?style=flat-square&labelColor=0B0C14&color=7B4FFF" alt=".NET Framework 4.8"></a>
  <a href="#-licence"><img src="https://img.shields.io/badge/licence-GPL_v3_%2F_commerciale-0B0C14?style=flat-square&labelColor=0B0C14&color=41B375" alt="Licence GPL v3 ou commerciale"></a>
  <a href="https://ofbridgelab.blogspot.com/2026/03/presentation-de-winmedic.html"><img src="https://img.shields.io/badge/blog-Ofbridge_Lab-0B0C14?style=flat-square&labelColor=0B0C14&color=FF8C00" alt="Blog"></a>
</p>

<p align="center">
  <a href="docs/captures/sombre_automatique.png">
    <img width="650" alt="WinMedic : la page Réparation automatique, thème sombre" src="docs/captures/sombre_automatique.png" />
  </a>
</p>

---

## 🎬 WinMedic en vidéo

<p align="center">
  <a href="https://youtu.be/zzLruLNsfZs">
    <img width="650" alt="Vidéo YouTube : WinMedic, réparer Windows en 1 clic, avec ou sans Internet" src="https://img.youtube.com/vi/zzLruLNsfZs/maxresdefault.jpg" />
  </a>
</p>

<p align="center">
  <a href="https://youtu.be/zzLruLNsfZs"><b>▶ Regarder la vidéo sur YouTube</b></a>
</p>

---

## 💡 Pourquoi WinMedic ?

Réparer Windows à la main, c'est taper plusieurs commandes dans le bon ordre, attendre entre chacune, puis déchiffrer leurs codes de retour. WinMedic s'en charge : un clic, cinq étapes qui s'enchaînent toutes seules, un rapport lisible.

Il est utile quand Windows présente ces symptômes :

- démarrage très lent, fond d'écran figé plusieurs minutes ;
- menu Démarrer ou barre des tâches qui ne répond plus ;
- Windows Update bloqué ;
- écrans bleus répétés ;
- fichiers système manquants ou endommagés ;
- contrôle après une désinfection.

La version .NET a été testée sur des PC de terrain.

> WinMedic répare Windows, pas le matériel. Si CHKDSK signale des erreurs, sauvegarde d'abord les données.

---

## 🩺 Réparation automatique en 1 clic

Clique sur **Lancer la réparation complète** et confirme : WinMedic enchaîne les cinq étapes sans autre intervention.

| Étape | Ce que fait WinMedic |
|---|---|
| **1. Point de restauration** | Active la protection du système si elle est coupée, puis crée un point de restauration |
| **2. Disque** | `chkdsk` en lecture seule : rien n'est modifié |
| **3. Composants** | `DISM /ScanHealth`, puis `DISM /RestoreHealth` |
| **4. Fichiers système** | `sfc /scannow` |
| **5. Nettoyage** | `DISM /StartComponentCleanup` |

Seule exception : si le point de restauration ou CHKDSK échoue, WinMedic te demande s'il faut continuer ou s'arrêter. Un redémarrage est recommandé à la fin.

**Suivre la réparation en direct.** L'étape en cours, l'avancement et le journal sont affichés, avec un bouton **Arrêter**.

<p align="center">
  <a href="docs/captures/sombre_progression.png">
    <img width="650" alt="Fenêtre de progression : étapes, avancement et bouton Arrêter" src="docs/captures/sombre_progression.png" />
  </a>
</p>

---

## 💿 Réparer sans Internet

Choisis une image ISO de Windows : WinMedic la monte, cherche l'édition installée et s'en sert comme source de fichiers. Il prévient si la version de l'ISO ne correspond pas au Windows installé.

Dans ce mode, `DISM /ScanHealth` n'est pas lancé.

---

## 📋 Un rapport clair, gardé automatiquement

Chaque étape reçoit un état : Réussi, Attention, Échec, Annulé, Non exécuté ou Non confirmé.

<p align="center">
  <a href="docs/captures/sombre_rapport.png">
    <img width="650" alt="Rapport de fin avec l'état de chaque étape (exemple fictif)" src="docs/captures/sombre_rapport.png" />
  </a>
</p>

Le rapport et son journal sont enregistrés à la fin de chaque opération :

- **sur la clé** : `reports\WinMedic_<date>_<PC>.txt`, à côté de `WinMedic.exe` ;
- **sur le PC réparé** : `C:\ProgramData\OfbridgeLab\WinMedic\`.

Ils contiennent le nom du PC et la version de Windows. WinMedic ne les envoie nulle part : relis-les avant de les partager.

> Un message que WinMedic ne reconnaît pas reste « Non confirmé » : il n'est jamais présenté comme une réussite.

---

## 🛠️ Outils avancés

Chaque commande peut aussi être lancée seule :

| Outil | Commande | Effet |
|---|---|---|
| **Vérifier le disque** | `chkdsk` | Lecture seule |
| **Réparer le disque** | `chkdsk /f /r` | Réparation planifiée au prochain démarrage |
| **Vérifier les composants** | `DISM /ScanHealth` | Analyse seule |
| **Réparer les composants** | `DISM /RestoreHealth` | Répare depuis Windows Update |
| **Réparer les fichiers système** | `sfc /scannow` | Remplace les fichiers endommagés |
| **Analyser le stockage** | `DISM /AnalyzeComponentStore` | Analyse seule |
| **Nettoyer les composants** | `DISM /StartComponentCleanup /ResetBase` | **Irréversible** : les mises à jour installées ne pourront plus être désinstallées |

<p align="center">
  <a href="docs/captures/sombre_outils.png">
    <img width="650" alt="Page Outils avancés, thème sombre" src="docs/captures/sombre_outils.png" />
  </a>
</p>

---

## 🎨 Apparence

Thème clair, sombre, ou celui de Windows.

<p align="center">
  <a href="docs/captures/clair_automatique.png">
    <img width="650" alt="La page Réparation automatique, thème clair" src="docs/captures/clair_automatique.png" />
  </a>
</p>

> Les captures viennent du mode aperçu, qui ne lance aucune commande : la progression et le rapport affichés sont des exemples.

---

## 📦 Installation

WinMedic est portable : un seul fichier, sans installation.

1. Télécharge `WinMedic.exe` depuis la [dernière release](https://github.com/ofbridge-lab/WinMedic/releases/latest).
2. Pose-le sur ta clé ou sur le PC, puis lance-le.

L'exe n'est pas signé : Windows SmartScreen peut afficher un avertissement au premier lancement. L'empreinte SHA-256 du fichier est indiquée dans la release.

**Compiler depuis les sources**, avec le [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) :

```powershell
git clone https://github.com/ofbridge-lab/WinMedic.git
cd WinMedic
dotnet build WinMedic.NET.sln
.\tools\Publier.ps1
```

`Publier.ps1` lance les 54 tests, puis crée `WinMedic.exe` dans `dist\WinMedic_NET_<version>\`.

Pour voir l'interface sans rien exécuter : `WinMedic.exe --apercu`.

---

## 🖥️ Prérequis

- Windows 10 ou 11
- .NET Framework 4.8
- Droits administrateur (WinMedic les demande au lancement)
- Internet, ou une image ISO de Windows

---

## 🗂️ Contenu du dépôt

| Dossier | Contenu |
|---|---|
| `src` | Moteur de réparation et interface WPF |
| `tests` | Tests du moteur ; aucun ne lance de réparation |
| `olds` | Composants graphiques Ofbridge Lab |
| `tools` | Scripts de publication et de captures |
| `powershell` | Version PowerShell 1.3.0, à l'origine du moteur actuel |

Les changements de chaque version sont dans le [changelog](CHANGELOG.md).

---

## 🤝 Contribuer

Un bug, une idée ? Ouvre une [issue](https://github.com/ofbridge-lab/WinMedic/issues) ou laisse un commentaire sur [l'article du blog](https://ofbridgelab.blogspot.com/2026/03/presentation-de-winmedic.html). Si tu joins un rapport, retire d'abord le nom du PC.

---

## 📄 Licence

Copyright © 2026-2027 Ofbridge Lab. WinMedic est proposé sous double licence :

- **[GPL v3](LICENSE)** : tu peux l'utiliser, le modifier et le redistribuer, à condition de distribuer aussi le code source sous GPL v3 ;
- **[licence commerciale](LICENSE-COMMERCIAL.md)** : pour l'intégrer à un produit sans les obligations de la GPL.

Les versions publiées jusqu'à la 1.2.1 restent sous [licence MIT](docs/LICENCE_MIT_jusqu-a-1.2.1.md). La police Lexend et les icônes Phosphor gardent leurs propres licences : voir [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

<p align="center">
  <b><a href="https://ofbridgelab.blogspot.com/">Ofbridge Lab</a></b> ·
  <a href="https://ofbridgelab.blogspot.com/p/telechargement.html">Téléchargement</a> ·
  <a href="https://linktr.ee/ofbridgelab">Linktree</a>
</p>
