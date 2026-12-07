// Omnichar Trainer tab for SwarmUI: datasets, captions, base models and runs, all through Swarm API routes.

class OmnicharTrainer {
    // Studio's image archs and bases, recommended first; its video archs train from clips, which this tab cannot upload.
    static ARCHS = {
        'z-image': { label: 'Z-Image', bases: [['deturbo', 'Z-Image De-Turbo'], ['turbo_adapter', 'Z-Image Turbo (+ training adapter)']] },
        'krea2': { label: 'Krea 2', bases: [['raw', 'Krea 2 RAW (recommended)'], ['turbo_adapter', 'Krea 2 Turbo (+ training adapter)']] },
        'flux1': { label: 'FLUX.1', bases: [['raw', 'FLUX.1 dev (required)']] },
        'flux2': { label: 'FLUX.2 klein', bases: [['raw', 'FLUX.2 klein Base 4B (recommended)'], ['raw_9b', 'FLUX.2 klein Base 9B (needs ~22GB)']] },
        'moss-image': { label: 'MOSS-Image', bases: [['sft', 'MOSS-Image SFT, int8 (recommended)'], ['sft_bf16', 'MOSS-Image SFT, bf16'], ['raw', 'MOSS-Image Base, int8'], ['raw_bf16', 'MOSS-Image Base, bf16']] },
    };

    constructor() {
        this.state = 'unknown';
        this.datasetId = null;
        this.showLog = false;
        this.wasTraining = false;
        this.modelsReady = false;
        this.downloading = false;
        setInterval(() => this.tick(), 4000);
    }

    el(id) {
        return document.getElementById(id);
    }

    visible() {
        let pane = this.el('omnichartrainer');
        return pane && pane.classList.contains('active');
    }

    make(tag, text, cls) {
        let node = document.createElement(tag);
        if (text != null) {
            node.textContent = text;
        }
        if (cls) {
            node.className = cls;
        }
        return node;
    }

    call(channel, args, callback) {
        genericRequest('OmnicharTrainerCall', { channel: channel, args: JSON.stringify(args) }, data => callback(data.value));
    }

    tick() {
        if (!this.visible()) {
            return;
        }
        genericRequest('OmnicharTrainerStatus', { include_log: this.showLog }, data => this.applyStatus(data), 0, () => {});
        if (this.state == 'running') {
            this.refreshRuns();
            if (this.downloading) {
                this.checkModels();
            }
        }
    }

    applyStatus(data) {
        let first = this.state != 'running' && data.state == 'running';
        this.state = data.state;
        let labels = { not_installed: 'not installed', installing: 'installing (this takes a while)', stopped: 'stopped', starting: 'starting', running: 'running', failed: 'failed, see log' };
        this.el('omnichar_state').textContent = labels[data.state] || data.state;
        this.el('omnichar_install_button').style.display = ['not_installed', 'failed', 'stopped'].includes(data.state) ? '' : 'none';
        this.el('omnichar_install_button').textContent = data.state == 'not_installed' ? 'Install trainer' : 'Reinstall / update';
        this.el('omnichar_start_button').style.display = ['stopped', 'failed'].includes(data.state) ? '' : 'none';
        this.el('omnichar_stop_button').style.display = data.state == 'running' ? '' : 'none';
        for (let card of document.querySelectorAll('.omnichar-needs-running')) {
            card.style.display = data.state == 'running' ? '' : 'none';
        }
        if (data.log) {
            this.el('omnichar_log').textContent = data.log.join('\n');
        }
        if (first) {
            this.populateArchs();
            this.refreshDatasets();
            this.refreshRuns();
        }
    }

    toggleLog() {
        this.showLog = !this.showLog;
        this.el('omnichar_log').style.display = this.showLog ? '' : 'none';
        this.tick();
    }

    install() {
        genericRequest('OmnicharTrainerInstall', {}, () => this.tick());
    }

    start() {
        genericRequest('OmnicharTrainerStart', {}, () => this.tick());
    }

    stop() {
        genericRequest('OmnicharTrainerStop', {}, () => this.tick());
    }

    refreshDatasets(selectId = null) {
        this.call('training:listDatasets', [], datasets => {
            let select = this.el('omnichar_dataset');
            select.replaceChildren();
            for (let dataset of datasets) {
                let option = this.make('option', dataset.triggerWord ? `${dataset.name} (${dataset.triggerWord})` : dataset.name);
                option.value = dataset.id;
                select.append(option);
            }
            this.datasetId = selectId || this.datasetId || (datasets[0] && datasets[0].id) || null;
            if (this.datasetId) {
                select.value = this.datasetId;
            }
            this.refreshItems();
        });
    }

    selectDataset() {
        this.datasetId = this.el('omnichar_dataset').value;
        this.refreshItems();
    }

    createDataset() {
        let name = this.el('omnichar_new_dataset').value.trim();
        if (!name) {
            showError('Name the dataset first.');
            return;
        }
        let input = { name: name, triggerWord: this.el('omnichar_trigger').value.trim() };
        this.call('training:createDataset', [input], dataset => {
            this.el('omnichar_new_dataset').value = '';
            this.refreshDatasets(dataset.id);
        });
    }

    refreshItems() {
        let box = this.el('omnichar_items');
        box.replaceChildren();
        if (!this.datasetId) {
            box.append(this.make('div', 'Create a dataset, then add 10 to 30 images of your subject.', 'omnichar-hint'));
            return;
        }
        this.call('training:listItems', [this.datasetId], items => {
            box.append(this.make('div', `${items.length} image${items.length == 1 ? '' : 's'}`, 'omnichar-hint'));
            for (let item of items) {
                let row = this.make('div', null, 'omnichar-item');
                let caption = this.make('textarea');
                caption.value = item.caption || '';
                caption.placeholder = 'Caption';
                caption.onchange = () => this.call('training:setCaption', [item.id, caption.value], () => {});
                let remove = this.make('button', 'Remove', 'basic-button');
                remove.onclick = () => this.call('training:removeItem', [item.id], () => this.refreshItems());
                row.append(caption, remove);
                box.append(row);
            }
        });
    }

    uploadFiles() {
        let files = [...this.el('omnichar_files').files];
        if (!this.datasetId || files.length == 0) {
            showError('Pick a dataset and some images first.');
            return;
        }
        let next = () => {
            let file = files.shift();
            if (!file) {
                this.el('omnichar_files').value = '';
                this.refreshItems();
                return;
            }
            let reader = new FileReader();
            reader.onload = () => genericRequest('OmnicharTrainerUpload', { dataset_id: this.datasetId, file_name: file.name, data: reader.result }, next, 0, e => { showError(`${file.name}: ${e}`); next(); });
            reader.readAsDataURL(file);
        };
        next();
    }

    autoCaption() {
        if (!this.datasetId) {
            return;
        }
        let style = this.el('omnichar_caption_style').value;
        this.el('omnichar_items').prepend(this.make('div', 'Captioning... the first run downloads the caption model.', 'omnichar-hint'));
        this.call('training:autoCaption', [this.datasetId, false, null, style], () => this.refreshItems());
    }

    populateArchs() {
        let select = this.el('omnichar_arch');
        select.replaceChildren();
        for (let [id, arch] of Object.entries(OmnicharTrainer.ARCHS)) {
            let option = this.make('option', arch.label);
            option.value = id;
            select.append(option);
        }
        this.archChanged();
        for (let id of ['omnichar_steps', 'omnichar_save_every', 'omnichar_resolution']) {
            this.el(id).onchange = () => this.showResolved();
        }
    }

    archChanged() {
        let arch = OmnicharTrainer.ARCHS[this.el('omnichar_arch').value];
        if (!arch) {
            return;
        }
        let select = this.el('omnichar_base');
        select.replaceChildren();
        for (let [value, label] of arch.bases) {
            let option = this.make('option', label);
            option.value = value;
            select.append(option);
        }
        this.showResolved();
        this.checkModels();
    }

    // The trainer needs base weights of its own; Core lists them and fetches them from a fixed list.
    modelParams() {
        return { hyperparams: { arch: this.el('omnichar_arch').value, baseMode: this.el('omnichar_base').value } };
    }

    checkModels() {
        this.call('models:requirements', ['train/lora', this.modelParams()], req => {
            let missing = (req.components || []).filter(c => !c.present && !c.optional);
            this.modelsReady = req.allPresent || missing.length == 0;
            let label = this.el('omnichar_models');
            if (this.modelsReady) {
                this.downloading = false;
                label.textContent = 'Base model ready.';
            }
            else {
                let names = missing.map(c => c.label || c.id).join(', ');
                label.textContent = this.downloading ? `Downloading: ${names}...` : `Needs: ${names}.`;
            }
            this.el('omnichar_download_button').style.display = this.modelsReady || this.downloading ? 'none' : '';
        });
    }

    downloadModels() {
        this.downloading = true;
        this.call('models:download', ['train/lora', 'all', this.modelParams()], () => this.checkModels());
    }

    hyperparams() {
        let rank = parseInt(this.el('omnichar_rank').value);
        return {
            arch: this.el('omnichar_arch').value, baseMode: this.el('omnichar_base').value, baseQuant: 'auto', offload: 'auto',
            rank: rank, alpha: rank, learningRate: parseFloat(this.el('omnichar_lr').value),
            steps: parseInt(this.el('omnichar_steps').value), batchSize: 1, resolution: parseInt(this.el('omnichar_resolution').value),
            saveEvery: parseInt(this.el('omnichar_save_every').value), saveSnapshots: true, gpuIds: [],
            outputName: this.el('omnichar_output').value.trim(), loraScope: 'full', captionDropout: 0.05, flipAugment: false,
        };
    }

    showResolved() {
        let hp = this.hyperparams();
        let checkpoints = Math.floor(hp.steps / Math.max(1, hp.saveEvery));
        this.el('omnichar_resolved').textContent = `Trains at ${hp.resolution}px for ${hp.steps} steps, keeping ${checkpoints} checkpoint${checkpoints == 1 ? '' : 's'} you can export.`;
    }

    startRun() {
        if (!this.datasetId) {
            showError('Pick a dataset first.');
            return;
        }
        if (!this.modelsReady) {
            showError('Download the base model for this run first.');
            return;
        }
        this.call('training:start', [this.datasetId, this.hyperparams()], () => this.refreshRuns());
    }

    refreshRuns() {
        this.call('training:listRuns', [], runs => {
            let box = this.el('omnichar_runs');
            box.replaceChildren();
            let training = runs.some(r => r.status == 'training' || r.status == 'queued');
            if (this.wasTraining && !training) {
                // A finished LoRA only shows in Swarm's picker after a model refresh.
                genericRequest('TriggerRefresh', { strong: true }, () => {}, 0, () => {});
            }
            this.wasTraining = training;
            if (runs.length == 0) {
                box.append(this.make('div', 'No runs yet.', 'omnichar-hint'));
            }
            for (let run of runs) {
                box.append(this.runRow(run));
            }
        });
    }

    runRow(run) {
        let row = this.make('div', null, 'omnichar-run');
        let progress = run.totalSteps ? ` ${run.step} / ${run.totalSteps} steps` : '';
        row.append(this.make('b', run.name), this.make('span', ` ${run.status}${progress}`));
        let bar = this.make('div', null, 'omnichar-bar');
        let fill = this.make('div', null, 'omnichar-bar-fill');
        fill.style.width = `${Math.round((run.progressFraction || 0) * 100)}%`;
        bar.append(fill);
        row.append(bar);
        if (run.error) {
            row.append(this.make('div', run.error, 'omnichar-error'));
        }
        if (run.outputLoraPath) {
            row.append(this.make('div', `LoRA: Omnichar/${run.outputLoraPath.split(/[\\/]/).pop()}`, 'omnichar-hint'));
        }
        let actions = this.make('div', null, 'omnichar-row');
        let button = (label, onclick) => {
            let b = this.make('button', label, 'basic-button');
            b.onclick = onclick;
            actions.append(b);
        };
        if (run.status == 'training' || run.status == 'queued') {
            button('Cancel', () => this.call('training:cancel', [run.id], () => this.refreshRuns()));
        }
        if (run.status == 'interrupted' || run.status == 'failed') {
            button('Resume', () => this.call('training:resume', [run.id], () => this.refreshRuns()));
        }
        button('Checkpoints', () => this.showSnapshots(run, row));
        row.append(actions);
        return row;
    }

    showSnapshots(run, row) {
        this.call('training:snapshots', [run.id], snapshots => {
            let list = this.make('div', null, 'omnichar-snapshots');
            if (snapshots.length == 0) {
                list.append(this.make('div', 'No checkpoints yet.', 'omnichar-hint'));
            }
            for (let snap of snapshots) {
                let b = this.make('button', snap.loraPath ? `Step ${snap.step} (exported)` : `Export step ${snap.step}`, 'basic-button');
                b.onclick = () => this.call('training:exportSnapshot', [run.id, snap.step], () => {
                    b.textContent = `Step ${snap.step} (exported)`;
                    genericRequest('TriggerRefresh', { strong: true }, () => {}, 0, () => {});
                });
                list.append(b);
            }
            row.append(list);
        });
    }
}

let omnicharTrainer = new OmnicharTrainer();
