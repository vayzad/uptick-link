param([string]$CacheDir = (Join-Path $PSScriptRoot '.cache'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
function Expand-UptickDependency([string]$Id,[string]$Version,[string]$Digest) {
    $file = "$Id.$Version.nupkg"
    $archive = Join-Path $CacheDir $file
    if (!(Test-Path -LiteralPath $archive)) {
        Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/$Id/$Version/$file" -OutFile $archive
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $Digest) {throw "Unexpected SHA256 for $file"}
    $folder = Join-Path $CacheDir ([guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$folder)
    return $folder
}
function Add-UptickEntry($Archive,[string]$Name,[byte[]]$Data) {
    $entry=$Archive.CreateEntry($Name,[IO.Compression.CompressionLevel]::NoCompression)
    $entry.LastWriteTime=[DateTimeOffset]::new(2026,1,1,0,0,0,[TimeSpan]::Zero)
    $entry.ExternalAttributes=0
    $writer=$entry.Open()
    try{$writer.Write($Data,0,$Data.Length)}finally{$writer.Dispose()}
}
Push-Location -LiteralPath $PSScriptRoot
try {
    New-Item -ItemType Directory -Force $CacheDir,'out'|Out-Null
    $CacheDir=(Resolve-Path $CacheDir).Path
    $tools=Expand-UptickDependency 'microsoft.net.compilers.toolset' '4.12.0' 'FE24EF31A6FFCB7C49383D2FD362763DEE291AD9B9D98CC0C19EF80203B99EBC'
    $net=Expand-UptickDependency 'microsoft.netframework.referenceassemblies.net48' '1.0.3' '8A7E348538E7EB91351696911689F49E3D4F63F8BAB517432BBE159B8B1104A2'
    $csc="$tools\tasks\net472\csc.exe"
    $libs="$net\build\.NETFramework\v4.8"
    $opts=@('/nologo','/deterministic+','/optimize+','/debug-','/codepage:65001','/utf8output','/noconfig','/nostdlib+','/langversion:7.3',"/pathmap:$PSScriptRoot=/_")
    $opts+=@('mscorlib','System','System.Core','System.Xml','System.Web.Extensions','System.Windows.Forms','System.Drawing','System.Security','System.Xaml','WindowsBase','PresentationFramework','PresentationCore') | ForEach-Object { "/reference:$libs\$_.dll" }
    $opts+=@('/resource:src\Widget.xaml,Widget.xaml','src\Signals.cs','src\Widget.cs','src\Appearance.cs','src\Client.cs')
    & $csc /target:winexe /out:out\UptickLink.exe @opts
    if ($LASTEXITCODE) {throw 'Build failed'}
    & $csc /target:exe /main:UptickDesk.ClientTests /out:out\ClientTests.exe @opts src\ClientTests.cs
    if ($LASTEXITCODE) {throw 'Test build failed'}
    & .\out\ClientTests.exe
    if ($LASTEXITCODE) {throw 'Tests failed'}
    $zip='Uptick-Link-1.1.0-win-x64.zip'
    $guide=[IO.File]::ReadAllBytes("$PSScriptRoot\guide.ru.txt")
    $guideName='Инструкция.txt'
    $stream=[IO.File]::Create("$PSScriptRoot\out\$zip")
    try{
        $a=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true,[Text.Encoding]::UTF8)
        try{
            Add-UptickEntry $a 'UptickLink.exe' ([IO.File]::ReadAllBytes("$PSScriptRoot\out\UptickLink.exe"))
            Add-UptickEntry $a $guideName ([byte[]](@(239,187,191)+$guide))
        }finally{$a.Dispose()}
    }finally{$stream.Dispose()}
    $hashes=foreach($name in @('UptickLink.exe',$zip)){
        $sha=(Get-FileHash -LiteralPath "out\$name" -Algorithm SHA256).Hash.ToLowerInvariant()
        "$sha  $name"
    }
    [IO.File]::WriteAllText("$PSScriptRoot\out\SHA256SUMS.txt",($hashes -join [char]10)+[char]10,[Text.Encoding]::ASCII)
    $hashes
}finally{Pop-Location}
