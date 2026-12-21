// Archiveur : zippe un dossier en <dossier>_AAAAMMJJ-HHMM.zip, à côté du dossier.
// Utilisation :
//   Archiveur.exe <dossier> [<dossier> ...]   zippe chaque dossier
//   Archiveur.exe                              propose d'installer / désinstaller le menu contextuel
//   Archiveur.exe --install | --uninstall [--quiet]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Archiveur")]
[assembly: AssemblyProduct("Archiveur")]
[assembly: AssemblyCompany("Jean Browaeys")]
[assembly: AssemblyVersion("1.9.0.0")]
[assembly: AssemblyFileVersion("1.9.0.0")]
[assembly: AssemblyInformationalVersion("1.9.0")]
// Sans cette cible, .NET garde l'ancien comportement : chemins du zip en "\" au lieu de "/".
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

static class Archiveur
{
    internal const string Libelle = "Archivage horodaté";
    const string Cle = "ArchiveurZip";
    static readonly string[] ClesShell =
    {
        @"Software\Classes\Directory\shell\" + Cle,
        @"Software\Classes\Directory\Background\shell\" + Cle,
    };

    // Redirigeable par les essais.
    internal static string DossierInstallation = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Archiveur");

    internal static string ExeInstalle
    {
        get { return Path.Combine(DossierInstallation, "Archiveur.exe"); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        // Avant toute fenêtre ou tout contrôle.
        Theme.InitialiserDpi();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => Planter(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (s, e) => Planter(e.ExceptionObject as Exception);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        MiseAJour.SupprimerAncienExe();
        bool quiet = Array.IndexOf(args, "--quiet") >= 0;
        if (Array.IndexOf(args, "--install") >= 0) return Installer(quiet);
        if (Array.IndexOf(args, "--uninstall") >= 0) return Desinstaller(quiet);
        if (args.Length == 0) return ProposerInstallation();

        var arguments = new List<string>();
        foreach (string arg in args) if (!arg.StartsWith("--")) arguments.Add(arg);
        var erreurs = new List<string>();
        var dossiers = new List<string>();
        var twinCAT = new List<bool>();
        VerifierDossiers(arguments, dossiers, twinCAT, erreurs);

        if (quiet)
        {
            // Sans fenêtre : les dossiers l'un après l'autre, solution TwinCAT en archivage optimisé.
            for (int i = 0; i < dossiers.Count; i++) Executer(new Progression(dossiers[i], twinCAT[i]), erreurs);
            if (erreurs.Count > 0) Console.Error.WriteLine(string.Join("\n", erreurs));
            return erreurs.Count == 0 ? 0 : 1;
        }
        return Interactif(dossiers, twinCAT, erreurs);
    }

    internal static string FichierErreurs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Archiveur\erreur.log");

    // Exception non gérée : écrite dans erreur.log (date, pile d'appels), signalée, puis arrêt.
    static void Planter(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FichierErreurs));
            File.AppendAllText(FichierErreurs, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + ex + "\r\n\r\n");
        }
        catch { }
        try { Message("Erreur inattendue :\n\n" + (ex == null ? "inconnue" : ex.Message) + "\n\nDétail : " + FichierErreurs, MessageBoxIcon.Error); }
        catch { }
        Environment.Exit(1);
    }

    // Archivages avec fenêtre de progression : tous en parallèle, un thread par dossier. Un archivage lancé pendant
    // qu'une fenêtre est déjà ouverte s'y ajoute (instance unique) ; la fenêtre se ferme dès que tout est fini
    // (aucun message de fin).
    static int Interactif(List<string> dossiers, List<bool> twinCAT, List<string> erreurs)
    {
        if (dossiers.Count > 0)
        {
            using (var instance = new InstanceUnique())
            {
                if (instance.Premiere || !instance.Envoyer(dossiers, twinCAT))
                {
                    var travaux = new List<Travail>();
                    for (int i = 0; i < dossiers.Count; i++) travaux.Add(Lancer(dossiers[i], twinCAT[i], erreurs));
                    var fenetre = new FenetreProgression(travaux);
                    if (instance.Premiere) fenetre.Shown += (s, e) => instance.Ecouter(fenetre, erreurs);
                    Thread verification = MiseAJour.LancerVerification();
                    Application.Run(fenetre);
                    instance.Arreter();
                    AfficherErreurs(erreurs);
                    MiseAJour.Proposer(verification);
                    return erreurs.Count == 0 ? 0 : 1;
                }
            }
        }
        AfficherErreurs(erreurs);
        return erreurs.Count == 0 ? 0 : 1;
    }

    static void AfficherErreurs(List<string> erreurs)
    {
        lock (erreurs)
            if (erreurs.Count > 0) Message("Échec de l'archivage :\n\n" + string.Join("\n\n", erreurs), MessageBoxIcon.Error);
    }

    // Prépare l'archivage d'un dossier dans son propre thread : démarré aussitôt, ou au choix du type d'archivage
    // dans la fenêtre pour une solution TwinCAT.
    internal static Travail Lancer(string dossier, bool solution, List<string> erreurs)
    {
        var progression = new Progression(dossier, solution);
        var travail = new Travail(progression, new Thread(() => Executer(progression, erreurs)));
        if (!solution) travail.Demarrer(false);
        return travail;
    }

    static void Executer(Progression progression, List<string> erreurs)
    {
        try { Zipper(progression.Dossier, progression); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { lock (erreurs) erreurs.Add(Normal(progression.Dossier) + "\n  " + ex.Message); }
    }

    // Vérifie chaque dossier et repère les solutions TwinCAT (type d'archivage choisi ensuite dans la fenêtre de
    // progression) ; un dossier en erreur est signalé et écarté.
    internal static void VerifierDossiers(List<string> arguments, List<string> dossiers, List<bool> twinCAT, List<string> erreurs)
    {
        foreach (string arg in arguments)
        {
            try
            {
                string dossier = Preparer(arg);
                twinCAT.Add(EstSolutionTwinCAT(dossier));
                dossiers.Add(dossier);
            }
            catch (Exception ex) { erreurs.Add(arg + "\n  " + ex.Message); }
        }
    }

    // Chemin complet du dossier, sous forme étendue : aucune limite de 260 caractères pour les chemins qui en dérivent.
    static string Preparer(string chemin)
    {
        // GetFullPath rend aussi le nom long réel d'un nom court 8.3 (PROJET~1) passé par l'Explorateur.
        string dossier = Path.GetFullPath(chemin.Trim('"')).TrimEnd('\\');
        if (string.IsNullOrEmpty(Path.GetDirectoryName(dossier))) throw new InvalidOperationException("Impossible de zipper la racine d'un lecteur.");
        dossier = Etendu(dossier);
        if (!Directory.Exists(dossier)) throw new DirectoryNotFoundException("Dossier introuvable.");
        return dossier;
    }

    // Crée <parent>\<nom>_AAAAMMJJ-HHMM.zip contenant le dossier lui-même (comme Compress-Archive), en mode
    // TwinCAT optimisé si progression.TwinCAT est vrai.
    // Le zip est écrit sous un nom temporaire puis renommé : jamais de zip incomplet en cas d'échec ou d'annulation.
    public static string Zipper(string chemin, Progression progression)
    {
        string dossier = Preparer(chemin);
        string baseNom = dossier + "_" + DateTime.Now.ToString("yyyyMMdd-HHmm");
        string zip = baseNom + ".zip";
        for (int i = 2; File.Exists(zip); i++) zip = baseNom + "_" + i + ".zip";

        string temporaire = zip + ".part";
        try
        {
            if (File.Exists(temporaire)) File.Delete(temporaire);
            using (var flux = new FileStream(temporaire, FileMode.CreateNew))
            using (var archive = new ZipArchive(flux, ZipArchiveMode.Create))
                Remplir(archive, dossier, progression);
            File.Move(temporaire, zip);
        }
        catch
        {
            try { File.Delete(temporaire); } catch { }
            throw;
        }
        return zip;
    }

    // Ajoute le dossier (fichiers et sous-dossiers vides) sous "<nom>/", en suivant l'avancement en octets.
    // Mode TwinCAT : seulement ce qu'il faut pour reprendre le travail (voir ListerTwinCAT).
    // Dépôt git à la racine : ses objets sont regroupés pendant que le reste s'archive, puis le .git est archivé en
    // dernier, relu après le regroupement.
    static void Remplir(ZipArchive archive, string dossier, Progression progression)
    {
        string racine = Path.GetFileName(dossier);
        string depot = Path.Combine(dossier, ".git");
        using (Process regroupement = LancerRegroupement(dossier, depot))
        {
            var fichiers = new List<string>();
            var vides = new List<string>();
            if (progression.TwinCAT) ListerTwinCAT(dossier, fichiers, vides);
            else Parcourir(dossier, null, null, fichiers, vides);

            string prefixe = depot + "\\";
            Predicate<string> dansDepot = f => f.StartsWith(prefixe, StringComparison.OrdinalIgnoreCase);
            List<string> fichiersDepot = fichiers.FindAll(dansDepot);
            List<string> videsDepot = vides.FindAll(dansDepot);
            fichiers.RemoveAll(dansDepot);
            vides.RemoveAll(dansDepot);
            Interlocked.Exchange(ref progression.Total, Taille(fichiers) + Taille(fichiersDepot));

            var tampon = new byte[1 << 20];
            Ajouter(archive, racine, dossier, fichiers, vides, progression, tampon);
            if (regroupement != null && fichiersDepot.Count + videsDepot.Count > 0)
            {
                Attendre(regroupement, progression);
                fichiersDepot.Clear();
                videsDepot.Clear();
                Parcourir(depot, null, null, fichiersDepot, videsDepot);
                Interlocked.Exchange(ref progression.Total, Interlocked.Read(ref progression.Fait) + Taille(fichiersDepot));
            }
            Ajouter(archive, racine, dossier, fichiersDepot, videsDepot, progression, tampon);
        }
    }

    static long Taille(List<string> fichiers)
    {
        long total = 0;
        foreach (string f in fichiers)
        {
            // Un objet git peut disparaître pendant le regroupement.
            var info = new FileInfo(f);
            if (info.Exists) total += info.Length;
        }
        return total;
    }

    static void Ajouter(ZipArchive archive, string racine, string dossier, List<string> fichiers, List<string> vides,
                        Progression progression, byte[] tampon)
    {
        foreach (string sousDossier in vides)
            archive.CreateEntry(NomEntree(racine, dossier, sousDossier) + "/");

        foreach (string f in fichiers)
        {
            string nom = NomEntree(racine, dossier, f);
            progression.Fichier = nom;
            bool git = DansGit(dossier, f);
            try
            {
                // FileShare.ReadWrite : accepte aussi les fichiers ouverts par un autre logiciel (journaux…).
                FileStream source;
                try { source = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (FileNotFoundException) { if (git) continue; throw; }
                catch (DirectoryNotFoundException) { if (git) continue; throw; }
                // Les fichiers du dépôt git (.git\) sont déjà compressés : stockés tels quels, sans perte de temps.
                ZipArchiveEntry entree = archive.CreateEntry(nom, git ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                entree.LastWriteTime = DateZip(File.GetLastWriteTime(f));
                using (source)
                using (Stream cible = entree.Open())
                {
                    int lus;
                    while ((lus = source.Read(tampon, 0, tampon.Length)) > 0)
                    {
                        while (progression.Pause && !progression.Annule) Thread.Sleep(100);
                        if (progression.Annule) throw new OperationCanceledException();
                        cible.Write(tampon, 0, lus);
                        Interlocked.Add(ref progression.Fait, lus);
                    }
                }
            }
            catch (IOException ex) { throw new IOException(nom + " : " + ex.Message, ex); }
            catch (UnauthorizedAccessException ex) { throw new IOException(nom + " : " + ex.Message, ex); }
        }
    }

    // Vrai si le fichier est dans un dossier ".git" du dossier archivé (dépôt à la racine ou imbriqué).
    static bool DansGit(string dossier, string fichier)
    {
        string relatif = fichier.Substring(dossier.Length).TrimStart('\\');
        string[] parties = relatif.Split('\\');
        for (int i = 0; i < parties.Length - 1; i++)
            if (string.Equals(parties[i], ".git", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // Parcourt récursivement un dossier : fichiers et sous-dossiers vides, sauf les dossiers et fichiers exclus
    // (noms comparés sans tenir compte de la casse, motifs de fichier "*.ext" ou nom exact).
    static void Parcourir(string dossier, HashSet<string> dossiersExclus, string[] fichiersExclus, List<string> fichiers, List<string> vides)
    {
        foreach (string f in Directory.GetFiles(dossier))
            if (!Exclu(Path.GetFileName(f), fichiersExclus)) fichiers.Add(f);
        foreach (string d in Directory.GetDirectories(dossier))
        {
            if (dossiersExclus != null && dossiersExclus.Contains(Path.GetFileName(d))) continue;
            // Dossier supprimé entre-temps (dossier d'objets git vidé par le regroupement…) : ignoré.
            try
            {
                if (Directory.GetFileSystemEntries(d).Length == 0) vides.Add(d);
                else Parcourir(d, dossiersExclus, fichiersExclus, fichiers, vides);
            }
            catch (DirectoryNotFoundException) { }
        }
    }

    static bool Exclu(string nom, string[] motifs)
    {
        if (motifs == null) return false;
        foreach (string motif in motifs)
        {
            if (motif.StartsWith("*") ? nom.EndsWith(motif.Substring(1), StringComparison.OrdinalIgnoreCase)
                                      : string.Equals(nom, motif, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // Solution TwinCAT : un *.sln à la racine et un *.tsproj ou *.hmiproj à la racine ou jusqu'à deux niveaux en dessous.
    internal static bool EstSolutionTwinCAT(string dossier)
    {
        return Directory.GetFiles(dossier, "*.sln").Length > 0 && ContientProjetTwinCAT(dossier, 2);
    }

    static bool ContientProjetTwinCAT(string dossier, int profondeur)
    {
        if (Directory.GetFiles(dossier, "*.tsproj").Length > 0 || Directory.GetFiles(dossier, "*.hmiproj").Length > 0) return true;
        if (profondeur == 0) return false;
        foreach (string d in Directory.GetDirectories(dossier))
            if (ContientProjetTwinCAT(d, profondeur - 1)) return true;
        return false;
    }

    // Exclusions de repli, reprises du .gitignore TwinCAT3 de GitHub (dossier sans git).
    static readonly HashSet<string> DossiersExclusTwinCAT = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj", "Packages", ".engineering_servers", "_Boot", "_CompileInfo", "_Libraries",
    };
    static readonly string[] FichiersExclusTwinCAT = { "*.bak", "*.user", "*.~u", "*.tclrs", "debug.log" };

    // Contenu d'une solution TwinCAT : fichiers non ignorés par git (modifications en cours comprises) et dossier
    // .git complet ; sans git, liste d'exclusion fixe. Plus, pour chaque projet PLC, le dernier .compileinfo de son
    // _CompileInfo, qui permet de se connecter à l'automate sans recharger le programme, et son .tmc.
    static void ListerTwinCAT(string dossier, List<string> fichiers, List<string> vides)
    {
        string depot = Path.Combine(dossier, ".git");
        List<string> suivis = Directory.Exists(depot) ? ListerGit(dossier) : null;
        if (suivis != null)
        {
            foreach (string f in suivis) fichiers.Add(f);
            Parcourir(depot, null, null, fichiers, vides);
        }
        else Parcourir(dossier, DossiersExclusTwinCAT, FichiersExclusTwinCAT, fichiers, vides);

        // Les .compileinfo que git ne ferait pas ignorer sont remplacés par le seul plus récent.
        fichiers.RemoveAll(f => f.EndsWith(".compileinfo", StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(Path.GetFileName(Path.GetDirectoryName(f)), "_CompileInfo", StringComparison.OrdinalIgnoreCase));
        var presents = new HashSet<string>(fichiers, StringComparer.OrdinalIgnoreCase);
        foreach (string projet in fichiers.FindAll(f => f.EndsWith(".plcproj", StringComparison.OrdinalIgnoreCase)))
        {
            // Le .tmc du projet PLC, souvent ignoré par git, sert à afficher les liens des variables aux E/S.
            foreach (string tmc in Directory.GetFiles(Path.GetDirectoryName(projet), "*.tmc"))
                if (presents.Add(tmc)) fichiers.Add(tmc);

            string compileInfo = Path.Combine(Path.GetDirectoryName(projet), "_CompileInfo");
            if (!Directory.Exists(compileInfo)) continue;
            string recent = null;
            DateTime date = DateTime.MinValue;
            foreach (string f in Directory.GetFiles(compileInfo, "*.compileinfo"))
            {
                DateTime d = File.GetLastWriteTimeUtc(f);
                if (recent == null || d > date) { recent = f; date = d; }
            }
            if (recent != null) fichiers.Add(recent);
        }
    }

    // Fichiers suivis (avec leurs modifications) et nouveaux non ignorés, présents sur le disque ;
    // null si git est introuvable ou si la commande échoue (dossier qui n'est pas la racine d'un dépôt…).
    static List<string> ListerGit(string dossier)
    {
        string git = TrouverGit();
        if (git == null) return null;
        string sortie = ExecuterGit(git, dossier, "ls-files --cached --others --exclude-standard -z", Timeout.Infinite);
        if (sortie == null) return null;
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fichiers = new List<string>();
        foreach (string relatif in sortie.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string f = Path.Combine(dossier, relatif.Replace('/', '\\'));
            // Une entrée en conflit apparaît plusieurs fois ; un fichier supprimé du disque est écarté.
            if (vus.Add(f) && File.Exists(f)) fichiers.Add(f);
        }
        return fichiers;
    }

    static ProcessStartInfo InfoGit(string git, string dossier, string arguments)
    {
        return new ProcessStartInfo(git, "-C \"" + Normal(dossier) + "\" " + arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
        };
    }

    // Lance git et attend sa fin ; sortie standard, ou null si la commande échoue ou dépasse le délai (ms).
    static string ExecuterGit(string git, string dossier, string arguments, int delai)
    {
        using (Process p = Process.Start(InfoGit(git, dossier, arguments)))
        {
            p.ErrorDataReceived += (s, e) => { };
            p.BeginErrorReadLine();
            var sortie = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(delai))
            {
                ArreterGit(p);
                return null;
            }
            p.WaitForExit();
            return p.ExitCode == 0 ? sortie.Result : null;
        }
    }

    const int SeuilRegroupement = 1000;
    const int DelaiRegroupement = 10 * 60 * 1000;

    // Dépôt git à la racine, git installé et au moins SeuilRegroupement objets non regroupés : lance "git repack -d"
    // (objets regroupés dans un pack, rien n'est supprimé de l'historique). null sinon, ou en cas d'erreur ou de refus
    // (dépôt d'un autre utilisateur…), sans gêner l'archivage.
    static Process LancerRegroupement(string dossier, string depot)
    {
        try
        {
            if (!Directory.Exists(depot)) return null;
            string git = TrouverGit();
            if (git == null) return null;
            string sortie = ExecuterGit(git, dossier, "count-objects -v", 30000);
            if (sortie == null) return null;
            foreach (string ligne in sortie.Split('\n'))
            {
                int nombre;
                if (ligne.StartsWith("count:") && int.TryParse(ligne.Substring(6).Trim(), out nombre) && nombre >= SeuilRegroupement)
                {
                    Process p = Process.Start(InfoGit(git, dossier, "repack -d -q"));
                    p.OutputDataReceived += (s, e) => { };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    return p;
                }
            }
        }
        catch { }
        return null;
    }

    // Attend la fin du regroupement (annulation possible) ; au-delà de DelaiRegroupement, il est arrêté et le dépôt
    // est archivé tel quel (un regroupement interrompu laisse le dépôt intact).
    static void Attendre(Process regroupement, Progression progression)
    {
        progression.Fichier = "Regroupement des objets git…";
        var chrono = Stopwatch.StartNew();
        try
        {
            while (!regroupement.WaitForExit(100))
            {
                if (progression.Annule) throw new OperationCanceledException();
                if (chrono.ElapsedMilliseconds > DelaiRegroupement)
                {
                    ArreterGit(regroupement);
                    return;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    // Arrête git et ses processus enfants (pack-objects…).
    static void ArreterGit(Process p)
    {
        try
        {
            using (Process kill = Process.Start(new ProcessStartInfo("taskkill.exe", "/T /F /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true }))
                kill.WaitForExit(10000);
            p.WaitForExit(5000);
        }
        catch { }
    }

    static string TrouverGit()
    {
        foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                string exe = Path.Combine(d.Trim().Trim('"'), "git.exe");
                if (d.Trim().Length > 0 && File.Exists(exe)) return exe;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    // Chemin sans le préfixe de forme étendue, pour un programme externe ou l'affichage.
    internal static string Normal(string chemin)
    {
        if (chemin.StartsWith(@"\\?\UNC\")) return @"\\" + chemin.Substring(8);
        if (chemin.StartsWith(@"\\?\")) return chemin.Substring(4);
        return chemin;
    }

    // Forme étendue d'un chemin complet (\\?\C:\... ou \\?\UNC\serveur\partage\...) : les API Windows
    // acceptent alors plus de 260 caractères, sans le réglage LongPathsEnabled ni droits administrateur.
    internal static string Etendu(string chemin)
    {
        if (chemin.StartsWith(@"\\?\") || chemin.StartsWith(@"\\.\")) return chemin;
        if (chemin.StartsWith(@"\\")) return @"\\?\UNC\" + chemin.Substring(2);
        return @"\\?\" + chemin;
    }

    static string NomEntree(string racine, string dossier, string chemin)
    {
        return racine + "/" + chemin.Substring(dossier.Length + 1).Replace('\\', '/');
    }

    // Le format zip ne stocke que les dates de 1980 à 2107.
    static DateTimeOffset DateZip(DateTime date)
    {
        if (date.Year < 1980) return new DateTime(1980, 1, 1);
        if (date.Year > 2107) return new DateTime(2107, 12, 31);
        return date;
    }

    const string LibelleEssais = "Inclure les versions d'essai";

    static int ProposerInstallation()
    {
        bool installe = Registry.CurrentUser.OpenSubKey(ClesShell[0]) != null;
        bool essais = MiseAJour.InclureEssais;
        bool oui;
        if (installe)
            oui = Dialogue.Afficher("Le menu \"" + Libelle + "\" est installé.\n\nLe désinstaller ?",
                                    MessageBoxIcon.Question, LibelleEssais, ref essais, "Oui", "Non") == 0;
        else
            oui = Dialogue.Afficher("Installer le menu contextuel \"" + Libelle + "\" pour les dossiers ?\n\n" +
                                    "L'outil sera copié dans " + DossierInstallation + " (aucun droit administrateur requis).",
                                    MessageBoxIcon.Question, LibelleEssais, ref essais, "Oui", "Non") == 0;
        if (essais != MiseAJour.InclureEssais) MiseAJour.InclureEssais = essais;
        if (!oui) return 0;
        return installe ? Desinstaller(false) : Installer(false);
    }

    static int Installer(bool quiet)
    {
        try
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            Directory.CreateDirectory(DossierInstallation);
            if (!string.Equals(Path.GetFullPath(exe), Path.GetFullPath(ExeInstalle), StringComparison.OrdinalIgnoreCase))
                File.Copy(exe, ExeInstalle, true);

            // Clic droit sur un dossier : %1 ; clic droit dans le fond d'un dossier ouvert : %V (dossier courant).
            EcrireVerbe(ClesShell[0], "\"%1\"");
            EcrireVerbe(ClesShell[1], "\"%V\"");
            if (!quiet) Message("Menu \"" + Libelle + "\" installé.", MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            if (!quiet) Message("Échec de l'installation :\n\n" + ex.Message, MessageBoxIcon.Error);
            else Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static void EcrireVerbe(string cle, string argument)
    {
        using (RegistryKey verbe = Registry.CurrentUser.CreateSubKey(cle))
        {
            verbe.SetValue("", Libelle);
            verbe.SetValue("Icon", "\"" + ExeInstalle + "\",0");
            verbe.SetValue("MultiSelectModel", "Player");
            using (RegistryKey commande = verbe.CreateSubKey("command"))
                commande.SetValue("", "\"" + ExeInstalle + "\" " + argument);
        }
    }

    static int Desinstaller(bool quiet)
    {
        foreach (string cle in ClesShell) Registry.CurrentUser.DeleteSubKeyTree(cle, false);

        // L'exe installé ne peut pas se supprimer lui-même pendant qu'il tourne : suppression différée.
        string exe = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        if (string.Equals(exe, Path.GetFullPath(ExeInstalle), StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c timeout /t 2 /nobreak >nul & rd /s /q \"" + DossierInstallation + "\"")
            { CreateNoWindow = true, UseShellExecute = false });
        }
        else if (Directory.Exists(DossierInstallation))
        {
            try { Directory.Delete(DossierInstallation, true); } catch { }
        }
        if (!quiet) Message("Menu \"" + Libelle + "\" désinstallé.", MessageBoxIcon.Information);
        return 0;
    }

    internal static void Message(string texte, MessageBoxIcon icone)
    {
        Dialogue.Afficher(texte, icone, "OK");
    }
}
