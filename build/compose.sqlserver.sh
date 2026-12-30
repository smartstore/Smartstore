cd "$(dirname "$0")/.." || exit 1
. ./build/compose.env.sh
docker-compose -f docker-compose.sqlserver.yml up -d
exitcode=$?
echo 'Press enter to exit...'; read dummy; exit "$exitcode"