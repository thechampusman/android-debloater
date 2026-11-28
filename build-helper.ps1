# Builds helper\applister.jar (the small program that runs on the phone to read app names + icons).
# You only need this if you change helper\AppLister.java - a prebuilt applister.jar is already included.
# Requires a JDK (javac). Downloads android.jar (API stubs) and Google's D8 dexer into .buildtools\ once.

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$tools = Join-Path $root '.buildtools'
$androidJar = Join-Path $tools 'android.jar'
$r8Jar = Join-Path $tools 'r8.jar'
$ProgressPreference = 'SilentlyContinue'

New-Item -ItemType Directory -Force $tools | Out-Null
if (-not (Test-Path $androidJar)) {
    Write-Host 'Downloading android.jar...'
    Invoke-WebRequest -UseBasicParsing 'https://repo1.maven.org/maven2/com/google/android/android/4.1.1.4/android-4.1.1.4.jar' -OutFile $androidJar
}
if (-not (Test-Path $r8Jar)) {
    Write-Host 'Downloading D8 (r8.jar)...'
    Invoke-WebRequest -UseBasicParsing 'https://dl.google.com/android/maven2/com/android/tools/r8/9.5.24/r8-9.5.24.jar' -OutFile $r8Jar
}

$work = Join-Path $tools 'helper-build'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force "$work\classes", "$work\dex" | Out-Null

Write-Host 'Compiling AppLister.java...'
& javac --release 8 -Xlint:-options -cp $androidJar -d "$work\classes" (Join-Path $root 'helper\AppLister.java')
if ($LASTEXITCODE -ne 0) { throw 'javac failed' }

Write-Host 'Converting to dex...'
$classFiles = @(Get-ChildItem -Recurse "$work\classes" -Filter *.class | ForEach-Object { $_.FullName })
& java -cp $r8Jar com.android.tools.r8.D8 --release --min-api 26 --lib $androidJar --output "$work\dex\applister.jar" $classFiles
if ($LASTEXITCODE -ne 0) { throw 'd8 failed' }

Copy-Item "$work\dex\applister.jar" (Join-Path $root 'helper\applister.jar') -Force
Write-Host 'OK -> helper\applister.jar'
