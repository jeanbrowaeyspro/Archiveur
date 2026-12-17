// Fenêtre de progression des archivages : une ligne par archivage (dossier, chemin, barre, octets traités, fichier
// en cours, boutons Pause et Annuler), comme les copies simultanées de l'Explorateur. Les archivages lancés après
// coup s'ajoutent à la même fenêtre. Pourcentage moyen dans le titre et sur le bouton de la barre des tâches.
// Se ferme seule quand tous les archivages sont finis.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// État partagé entre le thread d'archivage et la fenêtre.
public class Progression
{
    public readonly string Dossier;
    public readonly bool Solution;      // solution TwinCAT
    public volatile bool TwinCAT;       // archivage TwinCAT optimisé (par défaut pour une solution)
    public long Total;
    public long Fait;
    public volatile string Fichier = "";
    public volatile bool Annule;
    public volatile bool Pause;

    public Progression(string dossier, bool solution)
    {
        Dossier = dossier;
        Solution = solution;
        TwinCAT = solution;
    }

    public int Pourcentage
    {
        get
        {
            long total = Interlocked.Read(ref Total);
            return total <= 0 ? 0 : (int)Math.Min(100, Interlocked.Read(ref Fait) * 100 / total);
        }
    }
}

// Un archivage : son état et son thread, démarré seulement une fois le type d'archivage connu.
public class Travail
{
    public readonly Progression Progression;
    readonly Thread thread;
    volatile bool demarre;

    public Travail(Progression progression, Thread thread)
    {
        Progression = progression;
        this.thread = thread;
    }

    // Solution TwinCAT dont le type d'archivage reste à choisir.
    public bool EnAttente
    {
        get { return !demarre && !Progression.Annule; }
    }

    // Archivage fini, annulé ou abandonné avant de démarrer.
    public bool Termine
    {
        get { return demarre ? !thread.IsAlive : Progression.Annule; }
    }

    public void Demarrer(bool twinCAT)
    {
        Progression.TwinCAT = twinCAT;
        demarre = true;
        thread.Start();
    }
}

// Mesures de la mise en page, en pixels réels, déduites de la police de la fenêtre : la même pour toutes les lignes,
// quel que soit le moment où elles sont ajoutées, et recalculée au changement d'écran (DPI).
class Mesures
{
    internal readonly float U;          // pixels pour 1 pixel à 96 ppp
    internal readonly int Texte;        // hauteur d'une ligne de texte
    internal readonly int Bouton;       // hauteur d'un bouton
    internal readonly int LargeurBouton;
    internal readonly int Ecart;        // entre deux boutons
    internal readonly int Marge;
    readonly Font police;

    internal Mesures(Font police, params string[] textesBoutons)
    {
        this.police = police;
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            U = police.Size / Theme.Police.Size * g.DpiX / 96f;
        Texte = TextRenderer.MeasureText("Ag", police).Height;
        Bouton = Math.Max(Px(Theme.HauteurBouton), Texte + Px(12));
        LargeurBouton = Px(Theme.LargeurBouton);
        foreach (string t in textesBoutons) LargeurBouton = Math.Max(LargeurBouton, Largeur(t));
        Ecart = Px(Theme.EcartBoutons);
        Marge = Px(Theme.Marge);
    }

    internal int Px(float pixels96) { return (int)Math.Round(pixels96 * U); }

    // Largeur d'un bouton à sa mesure (texte et marges, au moins la largeur standard).
    internal int Largeur(string texteBouton)
    {
        return Math.Max(Px(Theme.LargeurBouton), TextRenderer.MeasureText(texteBouton, police).Width + Px(32));
    }
}

public class FenetreProgression : FenetreTheme
{
    const int Largeur = 640;

    readonly List<LigneArchivage> lignes = new List<LigneArchivage>();
    readonly Panel pile = new Panel();
    readonly Panel barreBoutons = new Panel();
    readonly Button btnToutAnnuler = new BoutonTheme("Tout annuler", false);
    readonly System.Windows.Forms.Timer minuterie = new System.Windows.Forms.Timer();
    ITaskbarList3 barreDesTaches;
    Mesures mesures;
    int termines;
    bool fermee;
    bool enPlacement;

    public FenetreProgression(IEnumerable<Travail> travaux)
    {
        // Mise en page calculée ici d'après la police, sans mise à l'échelle automatique.
        AutoScaleMode = AutoScaleMode.None;
        MinimizeBox = true;

        pile.Dock = DockStyle.Fill;
        pile.AutoScroll = true;
        pile.BackColor = Theme.Fond;
        pile.Resize += (s, e) => Placer();

        // Barre du bas, sur un fond distinct comme le dialogue, affichée seulement à partir de deux archivages.
        barreBoutons.Dock = DockStyle.Bottom;
        barreBoutons.BackColor = Theme.FondPied;
        btnToutAnnuler.AutoSize = false;
        btnToutAnnuler.MinimumSize = Size.Empty;
        btnToutAnnuler.Click += (s, e) => AnnulerTout();
        barreBoutons.Controls.Add(btnToutAnnuler);
        Controls.Add(pile);
        Controls.Add(barreBoutons);

        foreach (Travail travail in travaux) AjouterLigne(travail);
        Replacer();

        minuterie.Interval = 100;
        minuterie.Tick += (s, e) => Rafraichir();
        Rafraichir();
    }

    // Ajoute des archivages à la fenêtre ; false si elle est déjà en train de se fermer (à appeler dans le thread
    // de l'interface).
    public bool Ajouter(IEnumerable<Travail> travaux)
    {
        if (fermee) return false;
        bool question = false;
        foreach (Travail travail in travaux) { AjouterLigne(travail); question |= travail.EnAttente; }
        Replacer();
        Rafraichir();
        // Un type d'archivage à choisir : la fenêtre passe au premier plan.
        if (question)
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
        return true;
    }

    void AjouterLigne(Travail travail)
    {
        var ligne = new LigneArchivage(travail);
        lignes.Add(ligne);
        pile.Controls.Add(ligne);
    }

    // Recalcule les mesures, la taille de la fenêtre (hauteur limitée à 80 % de l'écran, défilement au-delà) et la
    // place de chaque élément.
    void Replacer()
    {
        mesures = new Mesures(Font, "Pause", "Reprendre", "Annuler", "Tout annuler");
        Mesures m = mesures;
        bool pied = lignes.Count > 1;
        barreBoutons.Visible = pied;
        int hauteurPied = pied ? m.Bouton + 2 * m.Px(Theme.MargePied) : 0;
        barreBoutons.Height = hauteurPied;

        int maxi = (int)(Screen.FromControl(this).WorkingArea.Height * 0.8);
        int hauteur = Math.Min(HauteurLignes() + hauteurPied, maxi);
        var taille = new Size(m.Px(Largeur), hauteur);
        enPlacement = true;
        if (ClientSize != taille) ClientSize = taille;
        enPlacement = false;
        Placer();

        if (IsHandleCreated)
        {
            Rectangle zone = Screen.FromControl(this).WorkingArea;
            if (Bottom > zone.Bottom) Top = Math.Max(zone.Top, zone.Bottom - Height);
        }
    }

    // Hauteur de toutes les lignes, marges comprises.
    int HauteurLignes()
    {
        Mesures m = mesures;
        int h = m.Px(20);
        foreach (LigneArchivage ligne in lignes) h += ligne.Hauteur(m) + m.Px(20);
        return h;
    }

    // Place les lignes l'une sous l'autre et le bouton Tout annuler dans l'alignement des boutons Annuler.
    void Placer()
    {
        if (mesures == null || enPlacement) return;
        Mesures m = mesures;
        pile.AutoScrollMinSize = new Size(0, HauteurLignes());
        int largeur = pile.ClientSize.Width - 2 * m.Marge;
        int y = m.Px(20) + pile.AutoScrollPosition.Y;
        foreach (LigneArchivage ligne in lignes)
        {
            ligne.Placer(m, new Rectangle(m.Marge, y, largeur, ligne.Hauteur(m)));
            y += ligne.Height + m.Px(20);
        }
        btnToutAnnuler.Bounds = new Rectangle(m.Marge + largeur - m.LargeurBouton, m.Px(Theme.MargePied),
            m.LargeurBouton, m.Bouton);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Replacer();
        CenterToScreen();
        try { barreDesTaches = (ITaskbarList3)new TaskbarList(); barreDesTaches.HrInit(); }
        catch { barreDesTaches = null; }
        minuterie.Start();
        Rafraichir();
    }

    // Changement d'écran (DPI) : nouvelle police, tout est recalculé.
    protected override void Redimensionner(int nouveauDpi)
    {
        base.Redimensionner(nouveauDpi);
        Replacer();
    }

    // Fermeture par la croix = annulation de tout ; la fenêtre se ferme quand les threads se sont arrêtés.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!fermee && lignes.Exists(l => !l.Travail.Termine)) { e.Cancel = true; AnnulerTout(); }
        base.OnFormClosing(e);
    }

    // Échap = Tout annuler, comme la croix.
    protected override bool ProcessDialogKey(Keys touche)
    {
        if (touche == Keys.Escape) { AnnulerTout(); return true; }
        return base.ProcessDialogKey(touche);
    }

    void AnnulerTout()
    {
        foreach (LigneArchivage ligne in lignes) ligne.Annuler();
    }

    public void Rafraichir()
    {
        bool change = false;
        for (int i = lignes.Count - 1; i >= 0; i--)
        {
            if (!lignes[i].Travail.Termine) continue;
            termines++;
            pile.Controls.Remove(lignes[i]);
            lignes[i].Dispose();
            lignes.RemoveAt(i);
            change = true;
        }
        if (lignes.Count == 0 && IsHandleCreated) { minuterie.Stop(); fermee = true; Close(); return; }
        if (change) Replacer();

        int somme = termines * 100;
        bool toutArrete = lignes.Count > 0;
        foreach (LigneArchivage ligne in lignes)
        {
            ligne.Rafraichir();
            somme += ligne.Travail.Progression.Pourcentage;
            Progression p = ligne.Travail.Progression;
            if (!p.Annule && !p.Pause && !ligne.Travail.EnAttente) toutArrete = false;
        }
        int total = termines + lignes.Count;
        int pct = total == 0 ? 0 : somme / total;
        Text = pct + " % - " + Archiveur.Libelle;

        if (barreDesTaches != null && IsHandleCreated)
        {
            try
            {
                barreDesTaches.SetProgressState(Handle, toutArrete ? TBPF.PAUSED : TBPF.NORMAL);
                barreDesTaches.SetProgressValue(Handle, (ulong)pct, 100);
            }
            catch { barreDesTaches = null; }
        }
    }

    internal static string Taille(long octets)
    {
        if (octets >= 1L << 30) return (octets / (double)(1L << 30)).ToString("0.00") + " Go";
        if (octets >= 1L << 20) return (octets / (double)(1L << 20)).ToString("0.0") + " Mo";
        return (octets / 1024.0).ToString("0") + " Ko";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) minuterie.Dispose();
        base.Dispose(disposing);
    }

    // Progression sur le bouton de la barre des tâches (ITaskbarList3, Windows 7 et plus).
    enum TBPF { NOPROGRESS = 0, INDETERMINATE = 1, NORMAL = 2, ERROR = 4, PAUSED = 8 }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    class TaskbarList { }

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        // ITaskbarList
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        // ITaskbarList2
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        // ITaskbarList3 (seules les deux premières méthodes servent)
        void SetProgressValue(IntPtr hwnd, ulong fait, ulong total);
        void SetProgressState(IntPtr hwnd, TBPF etat);
    }
}

// Une ligne de la fenêtre : nom du dossier et chemin complet à gauche, boutons Pause / Annuler à droite, centrés
// sur ces deux textes, puis la barre et les octets traités avec le fichier en cours. Pour une solution TwinCAT,
// d'abord la question du type d'archivage : boutons Optimisé TwinCAT / Tout le dossier à la place de Pause.
class LigneArchivage : Panel
{
    const string TexteOptimise = "Optimisé TwinCAT";
    const string TexteTout = "Tout le dossier";

    internal readonly Travail Travail;
    readonly Libelle lblDossier = new Libelle(false);
    readonly Libelle lblChemin = new Libelle(true);
    readonly Libelle lblDetail = new Libelle(true);
    readonly BarreProgression barre = new BarreProgression();
    readonly Button btnPause = new BoutonTheme("Pause", false);
    readonly Button btnAnnuler = new BoutonTheme("Annuler", false);
    readonly Button btnOptimise = new BoutonTheme(TexteOptimise, true);
    readonly Button btnTout = new BoutonTheme(TexteTout, false);
    readonly ToolTip bulle = new ToolTip { AutoPopDelay = 30000 };
    bool question;
    Mesures mesures;

    internal LigneArchivage(Travail travail)
    {
        Travail = travail;
        question = travail.EnAttente;
        BackColor = Theme.Fond;
        lblDossier.ForeColor = Theme.Texte;
        lblChemin.ForeColor = Theme.TexteSecondaire;
        lblDetail.ForeColor = Theme.TexteSecondaire;
        lblChemin.Text = Archiveur.Normal(travail.Progression.Dossier);
        barre.BackColor = Theme.Fond;
        foreach (Button b in new[] { btnPause, btnAnnuler, btnOptimise, btnTout }) { b.AutoSize = false; b.MinimumSize = Size.Empty; }
        btnPause.Click += (s, e) => BasculerPause();
        btnAnnuler.Click += (s, e) => Annuler();
        btnOptimise.Click += (s, e) => Choisir(true);
        btnTout.Click += (s, e) => Choisir(false);
        bulle.SetToolTip(btnOptimise, "Fichiers suivis par git avec leurs modifications en cours, historique git,\n" +
            "dernier .compileinfo de chaque projet PLC (connexion à l'automate sans rechargement),\n" +
            "fichier .tmc de chaque projet PLC (liens des variables aux E/S),\n" +
            "sans Packages, bin, obj, .vs…");
        bulle.SetToolTip(btnTout, "Archivage normal : tout le dossier.");
        Controls.AddRange(new Control[] { lblDossier, lblChemin, btnOptimise, btnTout, btnPause, btnAnnuler, barre, lblDetail });
        AfficherQuestion();
        Rafraichir();
    }

    // Boutons et barre selon que le type d'archivage reste à choisir ou non.
    void AfficherQuestion()
    {
        btnOptimise.Visible = btnTout.Visible = question;
        btnPause.Visible = barre.Visible = !question;
    }

    void Choisir(bool optimise)
    {
        if (!Travail.EnAttente) return;
        question = false;
        Travail.Demarrer(optimise);
        AfficherQuestion();
        if (mesures != null) Placer(mesures, Bounds);
        Rafraichir();
    }

    // Hauteur de l'en-tête (deux textes ou les boutons, le plus haut des deux).
    static int Entete(Mesures m) { return Math.Max(2 * m.Texte + m.Px(2), m.Bouton); }

    internal int Hauteur(Mesures m)
    {
        return Entete(m) + m.Px(12) + m.Px(6) + m.Px(8) + m.Texte;
    }

    internal void Placer(Mesures m, Rectangle zone)
    {
        mesures = m;
        Bounds = zone;
        int l = zone.Width;
        int entete = Entete(m);
        int xAnnuler = l - m.LargeurBouton;
        int yBoutons = (entete - m.Bouton) / 2;
        btnAnnuler.Bounds = new Rectangle(xAnnuler, yBoutons, m.LargeurBouton, m.Bouton);
        int xGauche;
        if (question)
        {
            int largeurTout = m.Largeur(TexteTout), largeurOptimise = m.Largeur(TexteOptimise);
            int xTout = xAnnuler - m.Ecart - largeurTout;
            xGauche = xTout - m.Ecart - largeurOptimise;
            btnTout.Bounds = new Rectangle(xTout, yBoutons, largeurTout, m.Bouton);
            btnOptimise.Bounds = new Rectangle(xGauche, yBoutons, largeurOptimise, m.Bouton);
        }
        else
        {
            xGauche = xAnnuler - m.Ecart - m.LargeurBouton;
            btnPause.Bounds = new Rectangle(xGauche, yBoutons, m.LargeurBouton, m.Bouton);
        }

        int largeurTextes = Math.Max(1, xGauche - m.Px(16));
        int yTextes = (entete - 2 * m.Texte - m.Px(2)) / 2;
        lblDossier.Bounds = new Rectangle(0, yTextes, largeurTextes, m.Texte);
        lblChemin.Bounds = new Rectangle(0, yTextes + m.Texte + m.Px(2), largeurTextes, m.Texte);

        int yBarre = entete + m.Px(12);
        barre.Bounds = new Rectangle(0, yBarre, l, m.Px(6));
        lblDetail.Bounds = new Rectangle(0, yBarre + m.Px(6) + m.Px(8), l, m.Texte);
    }

    internal void Annuler()
    {
        Travail.Progression.Annule = true;
        foreach (Button b in new[] { btnAnnuler, btnPause, btnOptimise, btnTout }) b.Enabled = false;
        lblDetail.Text = "Annulation…";
    }

    void BasculerPause()
    {
        Travail.Progression.Pause = !Travail.Progression.Pause;
        Rafraichir();
    }

    internal void Rafraichir()
    {
        Progression p = Travail.Progression;
        Fixer(lblDossier, System.IO.Path.GetFileName(p.Dossier) +
            (!p.Solution ? "" : question || p.TwinCAT ? " - Solution TwinCAT" : " - Solution TwinCAT, tout le dossier"));
        if (p.Annule) return;
        if (question) { Fixer(lblDetail, "Type d'archivage à choisir"); return; }
        barre.Valeur = p.Pourcentage;
        Fixer(btnPause, p.Pause ? "Reprendre" : "Pause");
        Fixer(lblDetail, (p.Pause ? "En pause - " : "") + FenetreProgression.Taille(Interlocked.Read(ref p.Fait)) +
            " / " + FenetreProgression.Taille(Interlocked.Read(ref p.Total)) + "   " + p.Fichier);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) bulle.Dispose();
        base.Dispose(disposing);
    }

    // Ne touche au texte que s'il change (évite de redessiner à chaque rafraîchissement).
    static void Fixer(Control controle, string texte)
    {
        if (controle.Text != texte) controle.Text = texte;
    }
}

// Texte sur une ligne, abrégé par "…" s'il dépasse (au milieu pour un chemin, pour garder le début et la fin).
class Libelle : Control
{
    readonly bool chemin;

    internal Libelle(bool chemin)
    {
        this.chemin = chemin;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Fond;
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, BackColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.NoPadding | (chemin ? TextFormatFlags.PathEllipsis : TextFormatFlags.EndEllipsis));
    }
}
