# Sourced by the compose.*.sh scripts. Expects the repository root as working directory.
# Creates .env with a random database password unless a password is already provided.
if [ ! -f .env ] && [ -z "$SMARTSTORE_DB_PASSWORD" ]; then
    random=$(LC_ALL=C tr -dc 'A-Za-z0-9' < /dev/urandom | head -c 32)
    if [ "${#random}" -ne 32 ]; then
        echo 'Could not generate a database password. Create .env from .env.example instead.' >&2
        exit 1
    fi

    # The fixed prefix satisfies the SQL Server password complexity rules.
    (umask 077 && printf 'SMARTSTORE_DB_PASSWORD=Aa1-%s\n' "$random" > .env) || exit 1

    echo 'Created .env with a random database password. You need it in the Smartstore installer.'
    echo 'NOTE: An existing database volume keeps its previous password.'
fi
