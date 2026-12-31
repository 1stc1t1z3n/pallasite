// @ts-check
// `@type` JSDoc annotations allow editor autocompletion and type checking
// (when paired with `@ts-check`).
// There are various equivalent ways to declare your Docusaurus config.
// See: https://docusaurus.io/docs/api/docusaurus-config

import {themes as prismThemes} from 'prism-react-renderer';
import remarkGithubAdmonitionsToDirectives from "remark-github-admonitions-to-directives";

/** @type {import('@docusaurus/types').Config} */
const config = {
  title: 'Pallasite',
  tagline: 'A server engine for Metin2, in C#/.NET',

  // The site is not published yet (private repository): this is the address GitHub Pages would give it
  url: 'https://1stc1t1z3n.github.io',
  baseUrl: process.env.CI ? '/pallasite/' : '/',

  organizationName: '1stc1t1z3n',
  projectName: 'pallasite',
  trailingSlash: false,

  onBrokenLinks: 'throw',
  onBrokenMarkdownLinks: 'warn',

  // Even if you don't use internationalization, you can use this field to set
  // useful metadata like html lang. For example, if your site is Chinese, you
  // may want to replace "en" with "zh-Hans".
  i18n: {
    defaultLocale: 'en',
    locales: ['en'],
  },
  markdown: {
    mermaid: true
  },
  themes: ['@docusaurus/theme-mermaid'],
  presets: [
    [
      'classic',
      /** @type {import('@docusaurus/preset-classic').Options} */
      ({
        docs: {
          path: '../guide',
          routeBasePath: '/',
          sidebarPath: './sidebars.js',
          editUrl: 'https://github.com/1stc1t1z3n/pallasite/tree/main/docs/site',
          beforeDefaultRemarkPlugins: [remarkGithubAdmonitionsToDirectives],
        },
        blog: false,
      }),
    ],
  ],
  themeConfig:
    /** @type {import('@docusaurus/preset-classic').ThemeConfig} */
    ({
      navbar: {
        title: 'Pallasite',
        items: [
          {
            type: 'docSidebar',
            sidebarId: 'tutorialSidebar',
            position: 'left',
            label: 'Docs'
          },
        ],
      },
      footer: {
        style: 'dark',
        links: [
          {
            title: 'Pages',
            items: [
              {
                label: 'Docs',
                to: '/',
              },
            ],
          },
          {
            title: 'More',
            items: [
              {
                label: 'GitHub',
                href: 'https://github.com/1stc1t1z3n/pallasite',
              },
              {
                label: 'Based on Quantum Core X',
                href: 'https://github.com/MeikelLP/quantum-core-x',
              },
            ],
          },
        ],
        copyright: `Copyright © ${new Date().getFullYear()} MeikelLP and contributors, Pallasite contributors. Licensed under MPL-2.0. Metin2 belongs to its owners; this project is not affiliated with Webzen or Gameforge. Built with Docusaurus.`,
      },
      prism: {
        theme: prismThemes.github,
        darkTheme: prismThemes.dracula,
      },
    }),
};

export default config;
