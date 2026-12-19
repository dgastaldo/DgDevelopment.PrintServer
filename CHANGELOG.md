# Changelog

## [1.16.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.15.0...server-v1.16.0) (2026-12-19)


### Features

* auto-open the main -&gt; develop merge-back PR after a release ([#194](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/194)) ([84927f0](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/84927f0e3681ba186c798c4b43b521a04846ee10))

## [1.15.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.14.0...server-v1.15.0) (2026-12-12)


### Features

* a secrets file for the service that the command line reads too ([cc3a5ad](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/cc3a5ad2be9026098c3c95963a263d85590e8e74))
* a secrets file for the service that the command line reads too ([6d85e8c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/6d85e8c7d7525d30452fc6439bcedade04f700b0))


### Bug Fixes

* guard the Unix file mode call in the secrets file test ([1d61e69](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/1d61e695aaa88d3240f0290d55c13bcac5e6383e))
* pin Microsoft.Bcl.Cryptography in the web UI too ([a1b0c05](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/a1b0c05961d52978e97a1f26d2d2581df22db10e))
* pin Microsoft.Bcl.Cryptography to 10.0.16 ([4599559](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/459955971bb49bffb9e7bf714c784e90b3ae305a))
* pin Microsoft.Bcl.Cryptography to 10.0.16 (known high severity vulnerability, GHSA-jhxf-6qff-p2jg) ([9849c4c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/9849c4cf8009893aadfdc78c160f72fb1bac6207))

## [1.14.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.13.0...server-v1.14.0) (2026-12-05)


### Features

* ask the CA for a 90 day certificate ([b5c3c98](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/b5c3c98da2c09f5d40580814f101b841743d8f42))
* the Windows setup reads the provisioner from the CA and asks for a 90 day certificate ([1e7b37f](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/1e7b37f79bdabbd95de6c73aa5eb925178339306))


### Bug Fixes

* ask for a 90 day certificate and keep short ones safe ([6b42475](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/6b42475f93dcef6a3514d0fbe9c9de53fbab3f15))
* ask the CA for its ACME provisioner and build both .pkg in one job ([40bd1ed](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/40bd1ed7d8705cac9bae81c0c8a414acdd710ed3))
* ask the CA for its ACME provisioner and build both .pkg in one job ([00666b3](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/00666b36a2b4cc741528e6bdb973bbc31e957963))
* warn about a short certificate only when its renewal is late and renew every six hours ([87eefbb](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/87eefbbc1bc6e9ad882edc830d7536635fed3be0))

## [1.13.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.12.0...server-v1.13.0) (2026-12-02)


### Features

* notifications by webhook and email ([40d8cec](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/40d8cec4c1c620a71ff565cb71ec06a96e8bc9a2))
* remember and manage the users of Identity in PrintServer ([57b97fb](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/57b97fb4719a6deeb1fc542ee032e00999a6cce2))
* show when the HTTPS certificate ends in the status page and the command line ([82f8408](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/82f8408366eca01b2f0fe349ca0bc3c1a9d9faee))
* the printserver command on macOS and Windows ([778ac55](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/778ac55274f30e54ffaf5ae213755b13fd508222))


## [1.12.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.11.0...server-v1.12.0) (2026-12-01)


### Features

* a page to manage the local users as an administrator ([436926d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/436926dbd4c14e6676c111d453c06e5f099ec3b1))
* a wizard for the Windows MSI with a box to set up HTTPS ([8b2d165](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/8b2d165a52453650cd7a2f0b9b222e351c49be58))


### Bug Fixes

* check the user argument of the Users page model ([a542a2d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/a542a2d4868d05aa4df83c73d9c29a607c0bb614))
* keep the configuration of the .rpm when the package is removed ([0b5ea6d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/0b5ea6d12c1c091ef1b0afb7283c42f2b677ceb0))

## [1.11.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.10.0...server-v1.11.0) (2026-12-01)


### Features

* an .rpm package for Fedora, RHEL and derivatives ([e419400](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/e419400f5373c9222010d777a4314fd8c6396bbd))
* ask the HTTPS questions in the .rpm, the macOS .pkg and the Windows MSI ([e4c19c9](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/e4c19c92b1b37d154dd152dfe025b148f4fba53a))
* HTTPS with nginx for Windows and a step-ca certificate ([17cc11a](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/17cc11a8f201b6c367294a3b7ad6c447601d4069))


### Bug Fixes

* ask the HTTPS questions of the .deb at priority high ([102d6f9](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/102d6f92fc5f4a7f86214fc6d53e1cfa9232a07c))

## [1.10.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.9.0...server-v1.10.0) (2026-11-30)


### Features

* a command line to look at and handle the queue ([#119](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/119)) ([ea422a6](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/ea422a63cf8cddc60092ebe16081feb4f84449d8))
* HTTPS with nginx and step-ca on any Linux with systemd and on macOS ([#124](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/124)) ([38149a3](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/38149a30817d900d63ace872f6a695e721391dc0))
* local users with a passphrase, and access from the local network ([570a86d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/570a86de585f8adf37925d35e6626befdd455f6a))
* set up nginx and an HTTPS certificate from step-ca with the .deb ([#122](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/122)) ([3ff0029](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/3ff002919d11375a0eec4975a0aff4445a42036b))


### Bug Fixes

* create the folders of every printer, the default one included ([2a54837](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/2a54837d475cc330ca3be93a653245d74d75948d))

## [1.9.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.8.1...server-v1.9.0) (2026-11-30)


### Features

* central queue folders, fixed folder structure, copies and collation ([#110](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/110)) ([e63d112](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/e63d11251278391f3c40e8aa3d1dc65dd02c9123))
* manual two-sided printing for printers without a duplex unit ([#109](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/109)) ([34ab303](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/34ab303ba7427ded346847d90e900c754a5fc5eb))

## [1.8.1](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.8.0...server-v1.8.1) (2026-11-28)


### Bug Fixes

* accept any ICU version in the .deb dependencies ([#105](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/105)) ([259f3ec](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/259f3ec7e39a9af8da74af8ea69dac2a8916c048))

## [1.8.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.7.0...server-v1.8.0) (2026-11-28)


### Features

* build a .deb package for Linux amd64 and arm64 ([#95](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/95)) ([344f500](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/344f5006a21a5fb2e404aeb16bef9e302340f35d))
* build a Windows MSI and ship the service installer in the zip ([#96](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/96)) ([ecc748a](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/ecc748a9f86bc704949af5caa28d800554271678))
* build an unsigned macOS .pkg and a Homebrew formula ([#97](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/97)) ([ad65b9c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/ad65b9cd1520a558381dd71aebebc709b5bef4ab))
* print the installer and update script messages in English or Italian ([#79](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/79)) ([391752e](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/391752e5ca6d00770abad6749b15a4c47e1e2f79))
* put the page language in the address and document nginx ([#93](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/93)) ([4f9ce81](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/4f9ce81d8f5e343e4fa8150b1897f95de65356af))
* show the status page in English or Italian ([#78](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/78)) ([2be4080](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/2be40803e0958bc28306dbb4bb810e4628a02ebf))
* use English names for queue folders, option folders and job states ([#77](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/77)) ([4aba15c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/4aba15c113fd30a345a62355532fcb940137e7d0))


### Bug Fixes

* resolve the remaining SonarCloud findings ([#87](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/87)) ([e426de3](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/e426de30d686666af6aa0c44ea8a3156a02c2b25))

## [1.7.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.6.0...server-v1.7.0) (2026-11-21)


### Features

* add the status web page with Identity login ([#75](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/75)) ([783ed0a](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/783ed0a22bd1c33a7c6e3c42f0fd90f98d2e9a1a))
* cancel, retry and query jobs, and submit files from code ([#74](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/74)) ([a87b5a3](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/a87b5a33070ddc4b60a7abc73f180b514ab42574))
* convert documents and images to PDF before printing ([#71](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/71)) ([eb02827](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/eb028270f07257553227c2c9304bacacd7716689))


### Bug Fixes

* resolve the remaining SonarCloud findings on develop ([#76](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/76)) ([d538b7b](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/d538b7b249b1ab510f528af03731bccc6d78d2a2))

## [1.6.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.5.0...server-v1.6.0) (2026-11-21)


### Features

* run as a Windows service, systemd unit and launchd daemon ([#69](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/69)) ([a3abd3b](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/a3abd3b71257dca913afb7cb9d2cc23733f05fd8))

## [1.5.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.4.0...server-v1.5.0) (2026-11-21)


### Features

* add the print worker ([#63](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/63)) ([a2caf3d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/a2caf3daab04ff6875f580050e88f45617b10b4d))
* choose orientation and duplex from option subfolders ([#65](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/65)) ([119543d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/119543db694d7de080c3d6d26247507218d02729))
* report printer problems from the CUPS, IPP and spooler backends ([#64](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/64)) ([1d9bcdb](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/1d9bcdb02143480253a7b0aac9460d81df610ec5))

## [1.4.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.3.0...server-v1.4.0) (2026-11-19)


### Features

* add the SQLite job queue ([#53](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/53)) ([fb51dae](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/fb51dae3acca74ed9951eefa60a9c58c19e0b52e))


### Bug Fixes

* simplify the watcher loops flagged by SonarCloud ([#51](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/51)) ([222b5a4](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/222b5a471bda3d28263c48b128ef03c14c2cd406))

## [1.3.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.2.2...server-v1.3.0) (2026-11-18)


### Features

* add the folder watcher ([#48](https://github.com/dgastaldo/DgDevelopment.PrintServer/issues/48)) ([61997c1](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/61997c1dca2e9a45bafceb416bf4c42cdcfe7d20))

## [1.2.2](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.2.1...server-v1.2.2) (2026-11-18)


### Bug Fixes

* address the remaining SonarCloud findings ([b7133a4](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/b7133a41fa0ef4f919df3b23959d224e9e68ad5f))
* address the remaining SonarCloud findings ([66cbaaa](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/66cbaaaec34ebd6d2314847014273229b9836280))
* configure the awaited RunAsync call to satisfy CA2007 ([31fa05a](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/31fa05a8d42468eb78f2d6b3e092e6299c44ff98))
* keep Kill void and document the swallowed exception instead of returning an unused bool ([b9e51d4](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/b9e51d4652558a567a0d7f8355e81c5c821b5f29))

## [1.2.1](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.2.0...server-v1.2.1) (2026-11-13)


### Bug Fixes

* open the develop to personal promotion PR instead of failing ([697ad40](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/697ad401d5132e02594b6fa6eb8e1f4b1df6e126))
* open the develop to personal promotion PR instead of failing ([1e1c594](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/1e1c594e9995ac743edeb41ea90eabc60577e815))

## [1.2.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.1.0...server-v1.2.0) (2026-11-13)


### Features

* add CUPS printer backend ([21e9e1c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/21e9e1cbf9f6e006271b759c1ddd46da3ce95c2b))
* add IPP printer backend ([c59364d](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/c59364d535e6f91633cde791041fe4660c420d8a))
* add IPP printer backend ([ccd1f64](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/ccd1f648cd944e00b5aa7eeed660b21d6ec639f8))
* add printer backend abstraction and fake backend ([0f1e382](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/0f1e3820d4b286fd4efaf9a0be9240a9b1e24d60))
* add printer backend abstraction and fake backend ([4ead002](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/4ead00283d9daf7f34e08cfeae8648eeda9989fc))
* add Windows spooler printer backend ([deadac4](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/deadac45337d5ff9ba16ef0607872bffea421c55))


### Bug Fixes

* pin IPP server certificates instead of accepting any certificate ([4f6be05](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/4f6be051641c7a3a4353f42748082a711d7de212))

## [1.1.0](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.0.1...server-v1.1.0) (2026-11-13)


### Features

* one release per environment using the release-please version ([0b77fd2](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/0b77fd2f11d1716653a558bfbe22b0a46c0a17e8))
* one release per environment using the release-please version ([444de6c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/444de6ca4d2fc98795d7d7022ba814fcf44c7ac9))

## [1.0.1](https://github.com/dgastaldo/DgDevelopment.PrintServer/compare/server-v1.0.0...server-v1.0.1) (2026-11-13)


### Bug Fixes

* address SonarCloud findings and renumber workflows ([514cd3c](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/514cd3c632ca536266f6319ef92abbe9f40ebce3))
* address SonarCloud findings in workflows and update script ([f5bed90](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/f5bed90ce014bd563acc3eb19079ed8382ea10f3))

## 1.0.0 (2026-11-13)


### Features

* scaffold solution ([8732641](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/8732641e5287a97cebc5bae056808e7bff3b6d5a))
* scaffold solution ([315b956](https://github.com/dgastaldo/DgDevelopment.PrintServer/commit/315b9567f97028deb153ebfd94e4caaac49d4700))
