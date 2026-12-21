#!/usr/bin/env bash

# Copyright (c) 2021-2026 community-scripts ORG
# Author: wxberroa
# License: MIT | https://github.com/community-scripts/ProxmoxVE/raw/main/LICENSE
# Source: https://github.com/wxberroa/contabot

source /dev/stdin <<<"$FUNCTIONS_FILE_PATH"
color
verb_ip6
catch_errors
setting_up_container
network_check
update_os

msg_info "Installing Dependencies"
$STD apt install -y libicu76
msg_ok "Installed Dependencies"

PG_VERSION="17" setup_postgresql
PG_DB_NAME="contabot" PG_DB_USER="contabot" setup_postgresql_db

fetch_and_deploy_gh_release "contabot" "wxberroa/contabot" "prebuild" "latest" "/opt/contabot" "contabot-linux-x64.tar.gz"
chmod +x /opt/contabot/Contabot.Web

msg_info "Configuring Contabot"
mkdir -p /etc/contabot /var/lib/contabot/keys
cat <<EOF2 >/etc/contabot/contabot.env
ASPNETCORE_URLS=http://0.0.0.0:8080
DataProtection__KeysPath=/var/lib/contabot/keys
Hosting__HttpsRedirection=false
ConnectionStrings__Contabot=Host=127.0.0.1;Port=5432;Database=${PG_DB_NAME};Username=${PG_DB_USER};Password=${PG_DB_PASS}
EOF2
chmod 600 /etc/contabot/contabot.env
msg_ok "Configured Contabot"

msg_info "Creating Service"
cat <<EOF2 >/etc/systemd/system/contabot.service
[Unit]
Description=Contabot
After=network-online.target postgresql.service
Wants=network-online.target
Requires=postgresql.service

[Service]
WorkingDirectory=/opt/contabot
EnvironmentFile=/etc/contabot/contabot.env
ExecStart=/opt/contabot/Contabot.Web
Restart=on-failure
RestartSec=5

[Install]
WantedBy=multi-user.target
EOF2
systemctl enable -q --now contabot
msg_ok "Created Service"

motd_ssh
customize
cleanup_lxc
