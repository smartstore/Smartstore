cd ..
docker build -t ghcr.io/smartstore/smartstore-linux .
exitcode=$?
echo 'Press enter to exit...'; read dummy; exit "$exitcode"