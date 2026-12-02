// Instance unique : le premier Archiveur lancé garde la fenêtre de progression et écoute un tube nommé.
// Les suivants lui envoient leurs dossiers (par dossier, une ligne : "1" pour une solution TwinCAT, sinon "0", puis
// le chemin ; ligne vide à la fin) et se terminent quand elle répond OK ; sinon (fenêtre en cours de fermeture), ils ouvrent leur propre fenêtre.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;

sealed class InstanceUnique : IDisposable
{
    // Un tube et un mutex par utilisateur et par session Windows.
    static readonly string Suffixe = WindowsIdentity.GetCurrent().User.Value + "_" + Process.GetCurrentProcess().SessionId;
    static readonly string NomTube = "Archiveur_" + Suffixe;

    readonly Mutex mutex;
    volatile bool arret;
    bool libere;
    Thread ecoute;

    // Vrai pour le premier processus lancé : c'est lui qui affiche la fenêtre.
    internal readonly bool Premiere;

    internal InstanceUnique()
    {
        bool cree;
        mutex = new Mutex(true, @"Local\Archiveur_" + Suffixe, out cree);
        Premiere = cree;
    }

    // Confie les dossiers à la fenêtre déjà ouverte ; false si elle n'a pas répondu ou les a refusés.
    internal bool Envoyer(List<string> dossiers, List<bool> twinCAT)
    {
        try
        {
            using (var tube = new NamedPipeClientStream(".", NomTube, PipeDirection.InOut))
            {
                tube.Connect(3000);
                // La fenêtre ouverte pourra passer au premier plan pour une question (droit reçu de l'Explorateur).
                AllowSetForegroundWindow(-1);
                var ecrivain = new StreamWriter(tube, new UTF8Encoding(false)) { AutoFlush = true };
                for (int i = 0; i < dossiers.Count; i++) ecrivain.WriteLine((twinCAT[i] ? "1" : "0") + dossiers[i]);
                ecrivain.WriteLine();
                return new StreamReader(tube, Encoding.UTF8).ReadLine() == "OK";
            }
        }
        catch (Exception) { return false; }
    }

    // Écoute dans un thread d'arrière-plan ; les dossiers reçus sont ajoutés à la fenêtre dans son thread.
    internal void Ecouter(FenetreProgression fenetre, List<string> erreurs)
    {
        ecoute = new Thread(() => Boucle(fenetre, erreurs)) { IsBackground = true };
        ecoute.Start();
    }

    void Boucle(FenetreProgression fenetre, List<string> erreurs)
    {
        while (!arret)
        {
            try
            {
                using (var tube = new NamedPipeServerStream(NomTube, PipeDirection.InOut, 1, PipeTransmissionMode.Byte))
                {
                    tube.WaitForConnection();
                    if (arret) return;
                    var lecteur = new StreamReader(tube, Encoding.UTF8);
                    var demandes = new List<string>();
                    string ligne;
                    while (!string.IsNullOrEmpty(ligne = lecteur.ReadLine())) demandes.Add(ligne);

                    bool accepte = false;
                    try
                    {
                        accepte = (bool)fenetre.Invoke(new Func<bool>(() =>
                        {
                            var travaux = new List<Travail>();
                            foreach (string demande in demandes)
                                travaux.Add(Archiveur.Lancer(demande.Substring(1), demande[0] == '1', erreurs));
                            if (fenetre.Ajouter(travaux)) return true;
                            // Fenêtre déjà fermée : ces archivages ne doivent pas démarrer.
                            foreach (Travail travail in travaux) travail.Progression.Annule = true;
                            return false;
                        }));
                    }
                    catch (Exception) { }

                    var ecrivain = new StreamWriter(tube, new UTF8Encoding(false)) { AutoFlush = true };
                    ecrivain.WriteLine(accepte ? "OK" : "NON");
                    try { tube.WaitForPipeDrain(); } catch (Exception) { }
                }
            }
            catch (IOException) { if (arret) return; Thread.Sleep(50); }
            catch (Exception) { return; }
        }
    }

    // À la fermeture de la fenêtre : plus de nouveaux archivages acceptés, le mutex est libéré aussitôt
    // (un archivage lancé ensuite ouvre sa propre fenêtre).
    internal void Arreter()
    {
        arret = true;
        if (ecoute != null)
        {
            // Débloque WaitForConnection.
            try { using (var client = new NamedPipeClientStream(".", NomTube, PipeDirection.Out)) client.Connect(500); }
            catch (Exception) { }
        }
        if (Premiere && !libere)
        {
            libere = true;
            try { mutex.ReleaseMutex(); } catch (Exception) { }
        }
    }

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processus);

    public void Dispose()
    {
        mutex.Dispose();
    }
}
