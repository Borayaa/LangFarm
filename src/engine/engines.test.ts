import test from 'node:test';
import assert from 'node:assert/strict';
import { createInitialGameState } from '../data/gameData';
import { applyDroneAction, getCropCurrentYield, unlockUpgradeNode } from './farmSimulation';
import { FarmDatabase } from './sqliteEngine';
import { executeJavaScript } from './javaEngine';
import { executeRScript } from './rEngine';
import { executePythonScript } from './pythonEngine';
import { buildProtonEditorCommands } from '../data/linuxGuideData';

test('SQLite database initializes with authentic Carrot cost (2 Hay + 2 Wood) and Grass yield upgrade (1 -> 10)', async () => {
  const state = createInitialGameState();
  const db = await FarmDatabase.create(state);

  // Check Carrot planting cost
  const costRes = db.executeSingle(`
    SELECT resource_name, cost_amount
    FROM planting_costs
    WHERE crop_id = 'Carrot'
    ORDER BY resource_name;
  `);
  assert.equal(costRes.error, undefined);
  assert.deepEqual(costRes.rows, [
    ['Hay', 2],
    ['Wood', 2],
  ]);

  // Check Grass base yield before upgrade == 1
  const grassBefore = db.executeSingle(`SELECT base_yield, current_yield FROM crops WHERE id = 'Grass';`);
  assert.deepEqual(grassBefore.rows, [[1, 1]]);

  // Unlock Grass Yield Mastery and re-sync SQLite
  const unlocked = unlockUpgradeNode(state, 'grass_yield');
  assert.equal(unlocked.ok, true);
  assert.equal(getCropCurrentYield('Grass', unlocked.state.unlockedUpgrades), 10);
  db.syncFromGameState(unlocked.state);

  // Check Grass current_yield in SQLite jumped to 10!
  const grassAfter = db.executeSingle(`SELECT base_yield, current_yield FROM crops WHERE id = 'Grass';`);
  assert.deepEqual(grassAfter.rows, [[1, 10]]);

  // Verify schema metadata & foreign keys for D1 Studio ERD
  const schema = db.getSchemaMetadata();
  const plantingCostsMeta = schema.find((t) => t.name === 'planting_costs');
  assert.ok(plantingCostsMeta);
  assert.equal(plantingCostsMeta.foreignKeys[0]?.toTable, 'crops');

  // Verify D1 /tables command
  const tablesRes = db.executeScript('/tables');
  assert.equal(tablesRes.length, 1);
  assert.ok(tablesRes[0].rowCount >= 6);

  db.close();
});

test('Java OOP interpreter supports interfaces, implements validation, classes, constructors, extends/super, and polymorphism', () => {
  const state = createInitialGameState();
  const validJava = `
    interface Harvester {
      int bonus();
      void act();
    }

    class BaseBot {
      protected String tag;
      public BaseBot(String tag) {
        this.tag = tag;
      }
    }

    class FieldBot extends BaseBot implements Harvester {
      private int count;
      public FieldBot(String tag, int start) {
        super(tag);
        this.count = start;
      }
      public int bonus() {
        return this.count * 2;
      }
      public void act() {
        if (Farm.canHarvest()) {
          Farm.harvest();
          this.count = this.count + 1;
        }
        Farm.move(Direction.East);
      }
    }

    public class Main {
      public static void main(String[] args) {
        Harvester h = new FieldBot("UnitA", 3);
        h.act();
        FieldBot fb = (FieldBot) h;
        System.out.println(fb.tag + ":" + h.bonus());
      }
    }
  `;

  const res = executeJavaScript(validJava, state);
  assert.equal(res.error, undefined);
  assert.ok(res.javaStats);
  assert.deepEqual(res.javaStats.interfaces, ['Harvester']);
  assert.ok(res.javaStats.classes.includes('FieldBot'));
  assert.equal(res.javaStats.objectsCreated, 1);
  assert.equal(res.logs[0], 'UnitA:8');
  assert.ok(res.actions.some((a) => a.type === 'harvest'));
  assert.ok(res.actions.some((a) => a.type === 'move'));

  // Missing interface method must trigger a compile error!
  const invalidInterfaceJava = `
    interface Policy {
      void requiredMethod();
    }
    class BrokenBot implements Policy {
      public BrokenBot() {}
    }
    public class Main {
      public static void main(String[] args) {}
    }
  `;
  const errRes = executeJavaScript(invalidInterfaceJava, state);
  assert.ok(errRes.error && errRes.error.includes('must implement interface method'));
});

test('RStudio R interpreter executes farm_table, lm(), summary(), barplot(), and ggplot()', async () => {
  const state = createInitialGameState();
  const db = await FarmDatabase.create(state);
  const rCode = `
    crops <- farm_table("crops")
    fit <- lm(current_yield ~ growth_seconds, data = crops)
    summary(fit)
    barplot(crops$current_yield, names.arg = crops$name, main = "Yields")
    ggplot(crops, aes(x = name, y = current_yield)) + geom_bar(fill = "#F6821F") + labs(title = "GGPlot Yields")
  `;

  const { result } = executeRScript(rCode, state, db);
  assert.equal(result.error, undefined);
  assert.equal(result.rPlots?.length, 2);
  assert.equal(result.rPlots?.[0].title, 'Yields');
  assert.equal(result.rPlots?.[1].title, 'GGPlot Yields');
  assert.ok(result.rEnv?.some((v) => v.name === 'crops' && v.kind === 'data.frame'));
  assert.ok(result.rEnv?.some((v) => v.name === 'fit' && v.kind === 'lm'));

  db.close();
});

test('Python script runner and Carrot planting cost deduction work accurately', () => {
  const state = createInitialGameState();
  const py = `
    if can_harvest():
        harvest()
    till()
    plant(Entities.Carrot)
    print("Done")
  `;
  const res = executePythonScript(py, state);
  assert.equal(res.error, undefined);
  assert.equal(res.logs[0], 'Done');

  // Verify planting Carrot deducts 2 Hay and 2 Wood on tilled soil
  const tilled = applyDroneAction(state, { type: 'till' }, 'python');
  const planted = applyDroneAction(tilled.state, { type: 'plant', crop: 'Carrot' }, 'python');
  assert.equal(planted.ok, true);
  assert.equal(planted.state.resources.Hay, state.resources.Hay - 2);
  assert.equal(planted.state.resources.Wood, state.resources.Wood - 2);
});

test('Linux/Omarchy Proton path resolver builds exact AppID 2060160 path for Fresh save', () => {
  const cmds = buildProtonEditorCommands({
    installType: 'arch_native',
    saveName: 'Fresh',
    editor: 'nvim',
  });
  assert.equal(cmds.appId, '2060160');
  assert.ok(cmds.linuxProtonPath.includes('.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh'));
  assert.ok(cmds.symlinkCommand.includes('~/farmer-fresh') || cmds.symlinkCommand.includes('$HOME/farmer-fresh'));
  assert.ok(cmds.openEditorCommand.includes('nvim'));
});

test('Java SQL integration supports JDBC (DriverManager, PreparedStatement, ResultSet) and FarmDB against live SQLite', async () => {
  const state = createInitialGameState();
  const db = await FarmDatabase.create(state);

  const javaSqlCode = `
    public class Main {
      public static void main(String[] args) {
        Connection conn = DriverManager.getConnection("jdbc:sqlite:farm.db");
        PreparedStatement ps = conn.prepareStatement(
          "SELECT resource_name, cost_amount FROM planting_costs WHERE crop_id = ? ORDER BY resource_name"
        );
        ps.setString(1, "Carrot");
        ResultSet rs = ps.executeQuery();
        while (rs.next()) {
          System.out.println(rs.getString("resource_name") + "=" + rs.getInt("cost_amount"));
        }
        int grassYield = FarmDB.scalar("SELECT current_yield FROM crops WHERE id = 'Grass'");
        System.out.println("GrassYield=" + grassYield);
      }
    }
  `;

  const res = executeJavaScript(javaSqlCode, state, db);
  assert.equal(res.error, undefined);
  assert.deepEqual(res.logs, ['Hay=2', 'Wood=2', 'GrassYield=1']);
  assert.equal(res.sqlResults?.length, 2);

  // Unlock Grass Yield Mastery (1 -> 10) and re-query from Java!
  const upgraded = unlockUpgradeNode(state, 'grass_yield');
  db.syncFromGameState(upgraded.state);
  const res2 = executeJavaScript(javaSqlCode, upgraded.state, db);
  assert.equal(res2.error, undefined);
  assert.deepEqual(res2.logs, ['Hay=2', 'Wood=2', 'GrassYield=10']);

  db.close();
});

test('R SQL integration supports DBI::dbConnect(RSQLite::SQLite()), dbListTables, dbReadTable, and dbGetQuery', async () => {
  const state = createInitialGameState();
  const db = await FarmDatabase.create(state);

  const rDbiCode = `
    library(DBI)
    library(RSQLite)
    con <- DBI::dbConnect(RSQLite::SQLite(), ":memory:")
    tbls <- dbListTables(con)
    costs <- DBI::dbGetQuery(con, "SELECT resource_name, cost_amount FROM planting_costs WHERE crop_id = 'Carrot' ORDER BY resource_name")
    crops <- dbReadTable(con, "crops")
    dbDisconnect(con)
  `;

  const { result, envMap } = executeRScript(rDbiCode, state, db);
  assert.equal(result.error, undefined);
  assert.equal(result.sqlResults?.length, 1);
  const tbls = envMap.get('tbls');
  assert.ok(Array.isArray(tbls) && tbls.includes('crops') && tbls.includes('planting_costs'));
  const costsVar = result.rEnv?.find((v) => v.name === 'costs');
  assert.ok(costsVar && costsVar.kind === 'data.frame' && costsVar.dataFrame?.rows.length === 2);
  assert.equal(costsVar.dataFrame?.rows[0].resource_name, 'Hay');
  assert.equal(costsVar.dataFrame?.rows[0].cost_amount, 2);
  assert.equal(costsVar.dataFrame?.rows[1].resource_name, 'Wood');
  assert.equal(costsVar.dataFrame?.rows[1].cost_amount, 2);

  db.close();
});

test('Default SmartHarvester.java and yield_analysis.R execute cleanly with multiline SQL queries and plots', async () => {
  const { DEFAULT_FILES } = await import('../data/gameData');
  const state = createInitialGameState();
  const db = await FarmDatabase.create(state);

  const javaFile = DEFAULT_FILES.find((f) => f.language === 'java')!;
  const javaRes = executeJavaScript(javaFile.content, state, db);
  assert.equal(javaRes.error, undefined);
  assert.ok(javaRes.logs.some((l) => l.includes('Requires 2 Hay')));
  assert.ok(javaRes.logs.some((l) => l.includes('Requires 2 Wood')));

  const rFile = DEFAULT_FILES.find((f) => f.language === 'r')!;
  const { result: rRes } = executeRScript(rFile.content, state, db);
  assert.equal(rRes.error, undefined);
  assert.equal(rRes.rPlots?.length, 3);
  assert.ok(rRes.rEnv?.some((v) => v.name === 'carrot_costs' && v.kind === 'data.frame'));

  db.close();
});


