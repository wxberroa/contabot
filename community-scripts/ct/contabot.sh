#!/usr/bin/env bash
_cs_boot="${COMMUNITY_SCRIPTS_CORE_DIR:-$(dirname "${BASH_SOURCE[0]}")/../../core}/core/build.func"
source "$_cs_boot" 2>/dev/null || source <(curl -fsSL "${COMMUNITY_SCRIPTS_CORE_URL:-https://raw.githubusercontent.com/community-scripts/core/main}/core/build.func")

# Copyright (c) 2021-2026 community-scripts ORG
# Author: wxberroa
# License: MIT | https://github.com/community-scripts/ProxmoxVE/raw/main/LICENSE
# Source: https://github.com/wxberroa/contabot

APP="Contabot"
var_tags="${var_tags:-finance;budget}"
var_cpu="${var_cpu:-2}"
var_ram="${var_ram:-1024}"
var_disk="${var_disk:-8}"
var_os="${var_os:-debian}"
var_version="${var_version:-13}"
var_unprivileged="${var_unprivileged:-1}"

header_info "$APP"
variables
color
catch_errors

function update_script() {
  header_info
  check_container_storage
  check_container_resources

  if [[ ! -d /opt/contabot ]]; then
    msg_error "No ${APP} Installation Found!"
    exit
  fi

  if check_for_gh_release "contabot" "wxberroa/contabot"; then
    msg_info "Backing up database"
    mkdir -p /var/backups/contabot
    su postgres -c "pg_dump -Fc contabot" >"/var/backups/contabot/contabot-$(date +%Y%m%d-%H%M%S).dump"
    ls -1t /var/backups/contabot/*.dump | tail -n +6 | xargs -r rm -f
    msg_ok "Backed up database"

    msg_info "Stopping service"
    systemctl stop contabot
    msg_ok "Stopped service"

    CLEAN_INSTALL=1 fetch_and_deploy_gh_release "contabot" "wxberroa/contabot" "prebuild" "latest" "/opt/contabot" "contabot-linux-x64.tar.gz"
    chmod +x /opt/contabot/Contabot.Web

    msg_info "Starting service"
    systemctl start contabot
    msg_ok "Started service"
    msg_ok "Updated successfully!"
  fi
  exit
}

start
build_container
description

msg_ok "Completed Successfully!\n"
echo -e "${CREATING}${GN}${APP} setup has been successfully initialized!${CL}"
echo -e "${INFO}${YW} Access it using the following URL:${CL}"
echo -e "${TAB}${GATEWAY}${BGN}http://${IP}:8080${CL}"  # NOSONAR: URL local del LXC (sin TLS), igual que en el resto de scripts de community-scripts
