cd ..
docker build -t ghcr.io/smartstore/smartstore-linux -f NoBuild.Dockerfile .
exitcode=$?
echo 'Press enter to exit...'; read dummy; exit "$exitcode"