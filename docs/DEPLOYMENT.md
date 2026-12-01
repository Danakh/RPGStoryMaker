# Déploiement d'un serveur Soroto

Ce guide installe un serveur Soroto ouvert à des joueurs à distance, sur une machine Windows. Il s'appuie sur deux applications :

- **Soroto Server** (`soroto-server`), sur la machine du serveur : base de données, comptes, Server Test Model, publication et lancement du serveur de jeu (`Rpg.Server`).
- **Le pont Soroto** (`soroto-bridge`), chez chaque joueur : il prête au serveur les modèles d'IA de sa machine (LM Studio, Ollama, Claude Code, Codex, API Anthropic, OpenAI…).

Décisions et architecture : [SERVER.md](SERVER.md).

## Prérequis

- Windows 10 ou 11 (Soroto Server n'a été essayé que sous Windows).
- [SDK .NET 10](https://dotnet.microsoft.com/download) et [git](https://git-scm.com), dans le `PATH`.
- Facultatif : [LM Studio](https://lmstudio.ai/download), pour proposer **Server Test Model** (le modèle chargé dans LM Studio, partagé par tous les joueurs). C'est le seul modèle qui tourne sur le serveur.
- Un port ouvert vers Internet (7019 par défaut) : règle de pare-feu Windows et, derrière une box, redirection de port.

## Première installation

1. Clonez le dépôt, par exemple dans `C:\Soroto` :
   ```
   git clone https://github.com/Danakh/RPGStoryMaker.git C:\Soroto
   ```
2. Lancez `updateLaunch.bat` (éventuellement `updateLaunch.bat 7019` pour fixer le port). Le script arrête ce qui tourne, fait un `git pull`, compile Soroto Server dans `publish\manager` puis l'ouvre.
3. Dans Soroto Server, onglet **Base de données** : cliquez « Créer la base ». Elle est créée dans `publish\data\soroto.db`, et l'emplacement se change dans l'onglet Réglages. Soroto Server publie alors le serveur de jeu (`publish\server`) et le démarre.
4. Onglet **Réglages** :
   - réglez l'**adresse publique**, celle que les joueurs utilisent, par exemple `http://soroto.example.com:7019`. Elle sert aux liens d'invitation ;
   - créez la **règle de pare-feu** avec le bouton prévu (droits d'administrateur) ou la commande affichée ;
   - cochez « Lancer Soroto Server à l'ouverture de la session Windows » si la machine doit redémarrer seule.
5. Onglet **Comptes** : invitez-vous vous-même (e-mail seul), copiez le lien `…/invite#…`, ouvrez-le et choisissez votre mot de passe. Faites de même pour chaque joueur et envoyez-lui son lien (usage unique, 7 jours).
6. Publiez le pont pour les joueurs : onglet **Réglages**, section « Pont Soroto », bouton « Publier le pont » (ou `publishBridge.bat`). Les exécutables autonomes vont dans `publish\bridge\<plateforme>` (Windows, Linux, macOS Intel et Apple). La page **Outils** du site les propose aussitôt au téléchargement, sans redémarrage. L'option « Republier aussi le pont quand une mise à jour arrive » est cochée par défaut : Soroto Server recompile alors le pont à l'ouverture après chaque nouveau commit, une fois le serveur démarré.

### Saves d'avant les comptes

Si le serveur a servi avant les comptes, ses parties ne sont plus visibles tant qu'elles ne sont pas rattachées à un compte. Dans l'onglet Comptes, sélectionnez le compte puis cliquez « Rattacher les anciennes sauvegardes ».

## Côté joueur

1. Page **Outils** du site : téléchargez le pont pour votre système et lancez-le (un seul fichier, rien à installer).
2. Dans le pont : adresse du serveur, e-mail, mot de passe, puis « Se connecter ». « Se souvenir de moi » garde les identifiants chiffrés sur la machine.
3. Ajoutez un modèle : « Détecter » trouve Claude Code, Codex (OpenAI, avec un abonnement ChatGPT : `npm install -g @openai/codex` puis `codex login`), LM Studio et Ollama. Cliquez ensuite « Tester » ; le formulaire indique quoi faire si quelque chose manque.
4. Sur la page Outils, choisissez le modèle du MJ, des résumés et de l'auteur. Gardez le pont ouvert (il se range dans la zone de notification) pendant que vous jouez.

## HTTPS

Deux possibilités :

- **Certificat sur le serveur.** Procurez-vous un certificat `.pfx`, par exemple avec [win-acme](https://www.win-acme.com) (Let's Encrypt). Dans l'onglet Réglages, réglez ensuite le port HTTPS (443 ou 7443), le chemin du `.pfx` et son mot de passe, qui est enregistré chiffré. Le HTTP redirige alors vers le HTTPS, et HSTS est envoyé.
- **Proxy inverse** (IIS, Caddy, nginx) qui gère lui-même le HTTPS et transmet au port HTTP du serveur. Laissez le port HTTPS à 0 et indiquez l'adresse du proxy dans « Adresses du proxy inverse ». Seul ce proxy est cru pour l'adresse réelle des clients. Exemple Caddy :
  ```
  soroto.example.com {
      reverse_proxy 127.0.0.1:7019
  }
  ```

Mettez l'adresse publique en `https://…` pour que les liens d'invitation soient en HTTPS. Le pont accepte les deux.

## Mises à jour

Relancez `updateLaunch.bat`. Le script :

- arrête Soroto Server et le serveur ;
- fait un `git pull --ff-only` ;
- recompile Soroto Server et le rouvre.

Soroto Server voit ensuite le nouveau commit. Il fait une **sauvegarde complète datée** (base et sauvegardes des joueurs), republie le serveur et le redémarre. Si la base a des migrations en retard, l'onglet Base de données propose de les appliquer, avec une copie datée de la base avant.

## Sauvegardes et restauration

- Onglet **Base de données**, section « Sauvegardes complètes ». Chaque archive (`backups\soroto-backup-AAAA-MM-JJ-HHMMSS-<motif>.zip`, à côté de la base) contient une copie cohérente de la base et tout le dossier `saves`.
- Une sauvegarde est faite avant chaque mise à jour ; les 10 dernières sont gardées. Le bouton « Sauvegarder maintenant » en ajoute une à la demande.
- « Restaurer la sauvegarde choisie » arrête le serveur, sauvegarde d'abord l'état actuel (`before-restore`), remplace la base et le dossier `saves`, puis relance le serveur.
- Copiez de temps en temps le dossier `backups` sur un autre disque.

## Exploitation au quotidien

- **Onglet Activité** :
  - pages de jeu ouvertes, ponts connectés (compte, machine, nombre de modèles) et appels au modèle en cours ;
  - dernières erreurs (modèles injoignables, erreurs inattendues) ;
  - **trace des appels au modèle** (prompts et réponses brutes, en mémoire seulement). Ne l'activez que pour un diagnostic : les prompts contiennent les parties des joueurs.
- **Journal** : affiché dans l'onglet Serveur et écrit dans `publish\data\logs\server-AAAA-MM-JJ.log`. On y trouve les connexions (web et pont, refus avec leur motif), les comptes créés, les ponts connectés ou déconnectés, les erreurs et les publications. Aucun contenu de partie ni mot de passe.
- **Limites** :
  - quotas par compte (parties, personnages, contenus), réglés dans l'onglet Réglages ;
  - débit : 10 connexions par minute et par adresse, 30 tours par minute et 20 générations de contenu par heure par compte. Ces valeurs se changent dans la section `Limits` de `publish\server\appsettings.json` (fichier remplacé à chaque publication) ou sur la ligne de commande du serveur.
- **Comptes** :
  - désactivation (fin immédiate des sessions et des jetons du pont) ;
  - révocation des jetons du pont ;
  - suppression à la demande du joueur (compte, parties, personnages, contenus).
- **Server Test Model** : activé ou non pour tous, URL de LM Studio, modèle facultatif. Pris en compte sans redémarrer.

## Dépannage

| Problème | Que faire |
|---|---|
| Le serveur ne démarre pas : « The Soroto database does not exist / is not up to date » | Onglet Base de données : créer la base, ou appliquer les mises à jour |
| Les joueurs n'arrivent pas jusqu'au site | Règle de pare-feu (onglet Réglages), redirection de port de la box, adresse publique |
| « Aucun modèle d'IA n'est disponible pour votre compte » | Le joueur lance son pont et y ajoute un modèle, ou l'administrateur active Server Test Model avec un modèle chargé dans LM Studio |
| Le pont dit « Ce pont est trop ancien » | Republier le pont (« Publier le pont » dans l'onglet Réglages, ou `publishBridge.bat`) ; le joueur télécharge la nouvelle version |
| 429 « Trop de demandes » | Limites de débit, voir « Exploitation au quotidien » |
| Publication en échec | Journal de l'onglet Serveur (sortie de `dotnet publish`) ; vérifier le SDK .NET 10 |

## Pour le développement

Le serveur se lance aussi sans Soroto Server :

```powershell
dotnet run --project src/Rpg.Server -- db migrate
dotnet run --project src/Rpg.Server -- invite moi@example.com --BaseUrl http://localhost:5000
dotnet run --project src/Rpg.Server
```

Le CLI (`rpg`) ne passe ni par les comptes ni par le pont : il garde tous les fournisseurs en local.
