# Essai de l'archivage simultané : crée trois dossiers de test (si absents), lance trois archivages
# à une seconde d'écart avec Outils\Archiveur.exe, attend la fin et affiche le journal d'erreurs éventuel.
$racine = Join-Path $env:TEMP 'EssaiArchiveur'
$exe = Join-Path $PSScriptRoot 'Outils\Archiveur.exe'
$journal = Join-Path $env:APPDATA 'Archiveur\erreur.log'

if (-not (Test-Path $exe)) { Write-Host "Outils\Archiveur.exe introuvable : lancer build.cmd d'abord."; Read-Host 'Entrée pour fermer'; exit 1 }
if (Test-Path $journal) { Remove-Item $journal }

# Données non compressibles : 3 dossiers de 40 fichiers de 5 Mo, pour que la barre avance assez longtemps.
$tampon = New-Object byte[] (5MB)
foreach ($nom in 'Essai_A', 'Essai_B', 'Essai_C') {
    $dossier = Join-Path $racine $nom
    if (Test-Path $dossier) { continue }
    New-Item -ItemType Directory -Path $dossier | Out-Null
    for ($i = 1; $i -le 40; $i++) {
        (New-Object Random).NextBytes($tampon)
        [IO.File]::WriteAllBytes((Join-Path $dossier "fichier_$i.bin"), $tampon)
    }
}

Get-ChildItem $racine -Filter '*.zip' | Remove-Item
$processus = @()
foreach ($nom in 'Essai_A', 'Essai_B', 'Essai_C') {
    $processus += Start-Process $exe -ArgumentList ('"' + (Join-Path $racine $nom) + '"') -PassThru
    Start-Sleep -Seconds 1
}
$processus | Wait-Process

Write-Host 'Archives créées :'
Get-ChildItem $racine -Filter '*.zip' | ForEach-Object { '  {0} ({1:N0} Mo)' -f $_.Name, ($_.Length / 1MB) }
if (Test-Path $journal) { Write-Host "`nErreur enregistrée :`n"; Get-Content $journal }
else { Write-Host "`nAucune erreur enregistrée." }
Read-Host "`nEntrée pour fermer"
