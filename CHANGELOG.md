# Changelog

## 2.0.0 — 1er janvier 2027

Première version C# / WPF publiée, entièrement refaite à partir de la version PowerShell.

- Un seul fichier `WinMedic.exe` : moteur et composants graphiques intégrés.
- Mise à jour possible par-dessus une ancienne version, depuis TechfiXhub ou à la main.
- Regroupe les changements des versions 0.1.0 à 0.1.4 ci-dessous.
- Fenêtre de progression : le journal déplié tient entièrement dans la fenêtre, avec une seule barre de défilement.
- Le journal s'ouvre sur les dernières lignes écrites.

## .NET 0.1.4 — 1er janvier 2027

- « Réparation guidée » devient « Réparation automatique » : un clic lance toute la séquence.

## .NET 0.1.3 — 1er janvier 2027

- Rapport et journal enregistrés automatiquement à la fin de chaque opération : à côté de l'exe et sur le PC réparé.
- Si l'une des deux copies échoue, l'autre est gardée et la raison est affichée.
- Fermeture forcée pendant une opération : le rapport partiel est enregistré.
- Nom du PC et version de Windows ajoutés au rapport.
- Licence : GPL v3 ou licence commerciale (les versions publiées jusqu'à la 1.2.1 restent sous MIT).

## .NET 0.1.2 — 1er décembre 2026 (essai interne)

- Page de réparation guidée allégée ; le journal est dans la fenêtre de progression et dans le rapport.

## .NET 0.1.1 — 1er décembre 2026 (essai interne)

- Point de restauration Windows créé avant les réparations.
- Fenêtre de progression avec avancement, journal en direct et bouton Arrêter.

## .NET 0.1.0 — 1er décembre 2026 (essai interne)

- Passage de PowerShell à C# / WPF, à partir du moteur 1.3.0.
- Nouvelle interface, en thème clair ou sombre.
- Rapport de fin avec un état et une explication pour chaque étape.
- Confirmation demandée avant DISM RestoreHealth et SFC.

## PowerShell 1.3.0 — 29 septembre 2026

- Lecteur et dossier de Windows détectés automatiquement.
- Après une erreur CHKDSK, choix de continuer ou d'arrêter.
- Mode ISO : `install.esd` accepté, édition installée sélectionnée, alerte si le build diffère.
- Arrêt et délai maximum fonctionnels pendant SFC.

Le détail est en tête de [`powershell/WinMedic.ps1`](powershell/WinMedic.ps1).

## PowerShell 1.2.1 et versions précédentes

Voir les [versions publiées](https://github.com/ofbridge-lab/WinMedic/releases).
