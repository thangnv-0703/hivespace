<script setup lang="ts">
// SCR-SEL-003 (FEAT-013). The route's page; its table and states come with the screen work.
import { PageHeader } from '@hivespace/ui'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
</script>

<template>
  <PageHeader
    :title="t('products.crumb')"
    :nav-label="t('common.breadcrumb')"
    :crumbs="[{ label: t('common.home'), to: '/' }, { label: t('products.crumb') }]"
  />
</template>
