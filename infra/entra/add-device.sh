#!/usr/bin/env bash
# Creates the Entra account of one shared tablet (T14): pos-01@<domain> with PosDevice, kds-01@<domain> with KdsDevice.
# Prints the password once: type it on the device at first sign-in; MSAL keeps it signed in with a refresh token,
# and a manager signs it in again if that expires. Keep the password out of chats and files.
#   infra/entra/add-device.sh <upn> <PosDevice|KdsDevice> <store id>
set -euo pipefail

UPN=${1:?e.g. pos-01@myshop.onmicrosoft.com}
ROLE=${2:?PosDevice or KdsDevice}
STORE=${3:?store id}
case "$ROLE" in PosDevice|KdsDevice) ;; *) echo "Role must be PosDevice or KdsDevice." >&2; exit 1 ;; esac

if ! az ad user show --id "$UPN" >/dev/null 2>&1; then
  PASSWORD="$(openssl rand -base64 24)"
  az ad user create --display-name "${UPN%%@*}" --user-principal-name "$UPN" --password "$PASSWORD" \
    --force-change-password-next-sign-in false >/dev/null
  echo "Created $UPN. Password (shown once): $PASSWORD"
fi
"$(dirname "$0")/assign-role.sh" "$UPN" "$ROLE" "$STORE"
